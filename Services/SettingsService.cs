using System.IO;
using System.Text.Json;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// JSON-backed user settings store in %LocalAppData%\PCMan\settings.json.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly string _settingsPath;

    public SettingsService(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            _settingsPath = customPath;
        }
        else
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan");
            Directory.CreateDirectory(dir);
            _settingsPath = Path.Combine(dir, "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(_settingsPath))
            {
                return new AppSettings();
            }

            if (File.Exists(_settingsPath))
            {
                string json = DiagnosticLogHelper.ReadSafeTextFile(_settingsPath, maxBytes: 1024 * 1024);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    return loaded with
                    {
                        AutoCoolThresholdCelsius = Math.Clamp(loaded.AutoCoolThresholdCelsius, 65, 95),
                        RamWatchdogMinFreeGb = double.IsFinite(loaded.RamWatchdogMinFreeGb)
                            ? Math.Clamp(loaded.RamWatchdogMinFreeGb, 0.5, 8.0)
                            : 2.0,
                        PollingIntervalMs = Math.Clamp(loaded.PollingIntervalMs, 1000, 10000),
                        AutoMaintenanceMinutes = Math.Clamp(loaded.AutoMaintenanceMinutes, 0, 240)
                    };
                }
            }
        }
        catch
        {
            // Fallback to defaults on corrupted, oversized, or unsafe file.
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            DiagnosticLogHelper.WriteAtomicUtf8Text(
                _settingsPath,
                JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch
        {
            // Ignore write errors on locked/read-only/unsafe filesystem.
        }
    }
}
