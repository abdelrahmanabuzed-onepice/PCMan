using System.Diagnostics;
using System.IO;
using System.Text;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Launches SFC/DISM repair tools, reads System EventLog errors, and exports sanitized health reports.
/// </summary>
public sealed class DiagnosticsService : IDiagnosticsService
{
    private static readonly HashSet<string> AllowedElevatedCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "sfc /scannow",
        "DISM /Online /Cleanup-Image /RestoreHealth"
    };

    public static bool IsAllowedElevatedCommand(string? command) =>
        !string.IsNullOrWhiteSpace(command) && AllowedElevatedCommands.Contains(command.Trim());

    public void LaunchElevatedCommand(string command)
    {
        if (!IsAllowedElevatedCommand(command))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/k {command.Trim()}",
                UseShellExecute = true,
                Verb = "runas"
            });
        }
        catch
        {
            // Ignore UAC cancellation or process launch errors.
        }
    }

    private const int MaxEventLogBackwardScanEntries = 2500;

    public Task<IReadOnlyList<SystemEventItem>> GetRecentSystemErrorsAsync(int maxCount = 10, CancellationToken cancellationToken = default)
    {
        int safeMax = Math.Clamp(maxCount, 1, 500);
        return Task.Run<IReadOnlyList<SystemEventItem>>(() =>
        {
            var list = new List<SystemEventItem>();
            try
            {
                using var log = new EventLog("System");
                int totalEntries = log.Entries.Count;
                int floor = Math.Max(0, totalEntries - MaxEventLogBackwardScanEntries);
                for (int i = totalEntries - 1; i >= floor && list.Count < safeMax; i--)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        EventLogEntry entry = log.Entries[i];
                        if (entry.EntryType == EventLogEntryType.Error)
                        {
                            string msg = entry.Message?.Split('\n')[0].Trim() ?? "System error";
                            list.Add(new SystemEventItem(entry.TimeGenerated, entry.Source, DiagnosticLogHelper.SanitizeLogText(msg)));
                        }
                    }
                    catch
                    {
                        // Skip unreadable EventLog entry without aborting the scan.
                    }
                }
            }
            catch
            {
                // EventLog access restricted.
            }

            return list;
        }, cancellationToken);
    }

    public static string BuildSanitizedHealthReportText(SystemSpecs specs, HardwareSnapshot snap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== PCMan System Health Report ===");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"OS: {DiagnosticLogHelper.SanitizeLogText(specs.OsName)} ({DiagnosticLogHelper.SanitizeLogText(specs.OsVersion)}, {DiagnosticLogHelper.SanitizeLogText(specs.Architecture)})");
        sb.AppendLine($"Motherboard: {DiagnosticLogHelper.SanitizeLogText(specs.MotherboardManufacturer)} {DiagnosticLogHelper.SanitizeLogText(specs.MotherboardProduct)} | BIOS: {DiagnosticLogHelper.SanitizeLogText(specs.BiosVersion)}");
        sb.AppendLine($"CPU: {DiagnosticLogHelper.SanitizeLogText(snap.CpuName)} | Load: {snap.CpuLoadPercent}% | Temp: {snap.CpuTempCelsius}C | Clock: {snap.CpuClockMhz} MHz");
        sb.AppendLine($"GPU: {DiagnosticLogHelper.SanitizeLogText(snap.GpuName)} | Load: {snap.GpuLoadPercent}% | VRAM: {snap.GpuVramUsedMb}/{snap.GpuVramTotalMb} MB");
        sb.AppendLine($"RAM: {snap.RamUsedGb}/{snap.RamTotalGb} GB ({snap.RamLoadPercent}%)");
        return sb.ToString();
    }

    public async Task<string> ExportHealthReportAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        string path = Path.Combine(desktop, $"PCMan_HealthReport_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        string content = BuildSanitizedHealthReportText(specs, snap);
        return await Task.Run(() => DiagnosticLogHelper.WriteAtomicUtf8Text(path, content, Encoding.UTF8), cancellationToken);
    }
}
