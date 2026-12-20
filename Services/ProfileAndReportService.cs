using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements profile presets, power plan backup/restore, and Obsidian Dark HTML/JSON report exports.
/// </summary>
public sealed class ProfileAndReportService : IProfileAndReportService
{
    private readonly IOptimizationService _optimization;
    private readonly string _appDataDir;

    public ProfileAndReportService(IOptimizationService optimization, string? customAppDataDir = null)
    {
        _optimization = optimization;
        _appDataDir = string.IsNullOrWhiteSpace(customAppDataDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan")
            : customAppDataDir;
        if (!DiagnosticLogHelper.HasSymlinkOrJunctionInPath(_appDataDir))
        {
            Directory.CreateDirectory(_appDataDir);
        }
    }

    private static string WriteAtomicUtf8Text(string targetPath, string content)
        => DiagnosticLogHelper.WriteAtomicUtf8Text(targetPath, content, Encoding.UTF8);

    public IReadOnlyList<ProfilePreset> LoadProfiles()
    {
        string path = Path.Combine(_appDataDir, "profiles.json");
        if (File.Exists(path) && !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(path))
        {
            try
            {
                string json = DiagnosticLogHelper.ReadSafeTextFile(path, maxBytes: 1024 * 1024);
                var loaded = JsonSerializer.Deserialize<List<ProfilePreset>>(json);
                if (loaded is { Count: > 0 })
                {
                    return loaded;
                }
            }
            catch
            {
                // Fall back to defaults.
            }
        }

        var defaults = new List<ProfilePreset>
        {
            new("Eco Travel", 5, 65, true, false),
            new("Silent AI", 5, 85, true, true),
            new("Stable Gaming", 85, 100, false, true),
            new("Turbo Max", 100, 100, false, false)
        };

        try
        {
            WriteAtomicUtf8Text(path, JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (UnauthorizedAccessException)
        {
            // Keep safe defaults in memory if profile directory is a symlink/junction.
        }
        return defaults;
    }

    public async Task<bool> ApplyProfileAsync(ProfilePreset profile, CancellationToken cancellationToken = default)
    {
        if (profile.PassiveCooling)
        {
            bool coolOk = await _optimization.SetSilentCoolModeAsync(cancellationToken);
            if (!coolOk)
            {
                return false;
            }

            return await _optimization.SetMaxCpuStateAsync(profile.MaxCpuPercent, cancellationToken);
        }

        return await _optimization.SetProcessorStateRangeAsync(
            profile.MinCpuPercent,
            profile.MaxCpuPercent,
            activeCooling: true,
            cancellationToken);
    }

    public async Task<string> BackupPowerPlanAsync(CancellationToken cancellationToken = default)
    {
        string backupPath = Path.Combine(_appDataDir, "backup.pow");
        if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(backupPath))
        {
            return "Backup aborted: unsafe symlink/junction path.";
        }

        (int exitCode, string exportStdOut, string stdErr) = await OptimizationService.RunPowerCfgCommandAsync(["/export", backupPath, "SCHEME_CURRENT"], cancellationToken);
        _ = exportStdOut;
        bool written = File.Exists(backupPath) && new FileInfo(backupPath).Length > 0;
        if (exitCode != 0 || !written)
        {
            // Clean up any 0-byte file powercfg /export creates before failing on insufficient privileges.
            try
            {
                if (File.Exists(backupPath) && new FileInfo(backupPath).Length == 0)
                {
                    File.Delete(backupPath);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }

            string detail = string.IsNullOrWhiteSpace(stdErr) ? $"exit code {exitCode}" : stdErr.Trim();
            return DiagnosticLogHelper.SanitizeLogText($"Backup failed ({detail}).");
        }

        return DiagnosticLogHelper.SanitizeLogText($"Backed up power plan to {backupPath}");
    }

    public async Task<string> RestorePowerPlanAsync(CancellationToken cancellationToken = default)
    {
        string backupPath = Path.Combine(_appDataDir, "backup.pow");
        if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(backupPath)) return "Restore aborted: unsafe symlink/junction path.";
        if (!File.Exists(backupPath)) return "No backup.pow found. Run Backup first.";
        if (new FileInfo(backupPath).Length == 0) return "Restore failed: backup.pow is empty (run Backup as Administrator first).";

        (int importExit, string importOut, string importErr) = await OptimizationService.RunPowerCfgCommandAsync(["/import", backupPath], cancellationToken);
        if (importExit != 0)
        {
            string detail = string.IsNullOrWhiteSpace(importErr) ? $"exit code {importExit}" : importErr.Trim();
            return DiagnosticLogHelper.SanitizeLogText($"Restore failed ({detail}).");
        }

        // /import only registers the scheme from the file and prints "Imported Power Scheme Successfully. GUID: <guid>"
        // without parenthesized plan names; activate it explicitly with /setactive.
        string? importedGuid = DiagnosticLogHelper.ParseImportedPowerSchemeGuid(importOut);
        if (importedGuid is null)
        {
            return "Backup imported, but its scheme GUID could not be read. Run 'powercfg /list' and activate it manually.";
        }

        (int activateExit, string activateStdOut, string activateErr) = await OptimizationService.RunPowerCfgCommandAsync(["/setactive", importedGuid], cancellationToken);
        _ = activateStdOut;
        if (activateExit != 0)
        {
            string detail = string.IsNullOrWhiteSpace(activateErr) ? $"exit code {activateExit}" : activateErr.Trim();
            return DiagnosticLogHelper.SanitizeLogText($"Backup imported as {importedGuid} but activation failed ({detail}).");
        }

        return DiagnosticLogHelper.SanitizeLogText($"Power plan backup imported and activated ({importedGuid}).");
    }

    public static string BuildDarkHtmlReport(SystemSpecs specs, HardwareSnapshot snap, int healthScore)
    {
        string osName = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(specs.OsName));
        string osVer = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(specs.OsVersion));
        string mbMfg = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(specs.MotherboardManufacturer));
        string mbProd = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(specs.MotherboardProduct));
        string biosVer = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(specs.BiosVersion));
        string cpuName = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(snap.CpuName));
        string gpuName = WebUtility.HtmlEncode(DiagnosticLogHelper.SanitizeLogText(snap.GpuName));
        return $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8" />
        <title>PCMan Obsidian Pro Report</title>
        <style>
          body { background:#07090E; color:#F1F5F9; font-family:Segoe UI,sans-serif; padding:32px; }
          .card { background:#0F131C; border:1px solid #1F2636; border-radius:12px; padding:20px; margin-bottom:16px; }
          h1, h2 { color:#D4AF37; margin-top:0; }
          .muted { color:#8E9BAE; }
        </style>
        </head>
        <body>
          <h1>PCMan Obsidian Pro — Health Report (Score: {{healthScore}}/100)</h1>
          <p class="muted">Generated: {{DateTime.Now:yyyy-MM-dd HH:mm:ss}}</p>
          <div class="card">
            <h2>Hardware</h2>
            <p><b>OS:</b> {{osName}} ({{osVer}})</p>
            <p><b>Motherboard:</b> {{mbMfg}} {{mbProd}} | BIOS: {{biosVer}}</p>
            <p><b>CPU:</b> {{cpuName}} — {{snap.CpuLoadPercent}}% | {{snap.CpuTempCelsius}}°C | {{snap.CpuClockMhz}} MHz</p>
            <p><b>GPU:</b> {{gpuName}} — {{snap.GpuLoadPercent}}% | VRAM: {{snap.GpuVramUsedMb}}/{{snap.GpuVramTotalMb}} MB</p>
            <p><b>RAM:</b> {{snap.RamUsedGb}}/{{snap.RamTotalGb}} GB ({{snap.RamLoadPercent}}%)</p>
          </div>
        </body>
        </html>
        """;
    }

    public static string BuildSanitizedJsonInventory(SystemSpecs specs, HardwareSnapshot snap)
    {
        string raw = JsonSerializer.Serialize(new { GeneratedAt = DateTime.Now, Specs = specs, LiveSnapshot = snap }, new JsonSerializerOptions { WriteIndented = true });
        return DiagnosticLogHelper.SanitizeLogText(raw);
    }

    public async Task<string> ExportDarkHtmlReportAsync(SystemSpecs specs, HardwareSnapshot snap, int healthScore, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), $"PCMan_Report_{DateTime.Now:yyyyMMdd_HHmmss}.html");
        string html = BuildDarkHtmlReport(specs, snap, healthScore);

        string safePath = await Task.Run(() => WriteAtomicUtf8Text(path, html), cancellationToken);
        Process.Start(new ProcessStartInfo { FileName = safePath, UseShellExecute = true });
        return safePath;
    }

    public async Task<string> ExportJsonInventoryAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), $"PCMan_Inventory_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        string json = BuildSanitizedJsonInventory(specs, snap);
        return await Task.Run(() => WriteAtomicUtf8Text(path, json), cancellationToken);
    }
}
