using System.IO;
using System.Text.Json;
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
            if (File.Exists(_settingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath));
                if (loaded is not null)
                {
                    return loaded with
                    {
                        AutoCoolThresholdCelsius = Math.Clamp(loaded.AutoCoolThresholdCelsius, 65, 95),
                        RamWatchdogMinFreeGb = Math.Clamp(loaded.RamWatchdogMinFreeGb, 0.5, 8.0),
                        PollingIntervalMs = Math.Clamp(loaded.PollingIntervalMs, 1000, 10000),
                        AutoMaintenanceMinutes = Math.Clamp(loaded.AutoMaintenanceMinutes, 0, 240)
                    };
                }
            }
        }
        catch
        {
            // Fallback to defaults on corrupted file.
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, JsonOpts));
        }
        catch
        {
            // Ignore write errors on locked/read-only filesystem.
        }
    }
}
