using System.Diagnostics;
using System.IO;
using System.Text;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Launches SFC/DISM repair tools, reads System EventLog errors, and exports health reports.
/// </summary>
public sealed class DiagnosticsService : IDiagnosticsService
{
    public void LaunchElevatedCommand(string command)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/k {command}",
                UseShellExecute = true,
                Verb = "runas"
            });
        }
        catch
        {
            // Ignore UAC cancellation or process launch errors.
        }
    }

    public Task<IReadOnlyList<SystemEventItem>> GetRecentSystemErrorsAsync(int maxCount = 10, CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<SystemEventItem>>(() =>
        {
            var list = new List<SystemEventItem>();
            try
            {
                using var log = new EventLog("System");
                for (int i = log.Entries.Count - 1; i >= 0 && list.Count < maxCount; i--)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        EventLogEntry entry = log.Entries[i];
                        if (entry.EntryType == EventLogEntryType.Error)
                        {
                            string msg = entry.Message?.Split('\n')[0].Trim() ?? "System error";
                            list.Add(new SystemEventItem(entry.TimeGenerated, entry.Source, msg));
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

    public async Task<string> ExportHealthReportAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        string path = Path.Combine(desktop, $"PCMan_HealthReport_{DateTime.Now:yyyyMMdd_HHmmss}.txt");

        var sb = new StringBuilder();
        sb.AppendLine("=== PCMan System Health Report ===");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"OS: {specs.OsName} ({specs.OsVersion}, {specs.Architecture})");
        sb.AppendLine($"Motherboard: {specs.MotherboardManufacturer} {specs.MotherboardProduct} | BIOS: {specs.BiosVersion}");
        sb.AppendLine($"CPU: {snap.CpuName} | Load: {snap.CpuLoadPercent}% | Temp: {snap.CpuTempCelsius}C | Clock: {snap.CpuClockMhz} MHz");
        sb.AppendLine($"GPU: {snap.GpuName} | Load: {snap.GpuLoadPercent}% | VRAM: {snap.GpuVramUsedMb}/{snap.GpuVramTotalMb} MB");
        sb.AppendLine($"RAM: {snap.RamUsedGb}/{snap.RamTotalGb} GB ({snap.RamLoadPercent}%)");

        await File.WriteAllTextAsync(path, sb.ToString(), Encoding.UTF8, cancellationToken);
        return path;
    }
}
