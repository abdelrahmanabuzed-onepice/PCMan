using System.Diagnostics;
using System.Text.RegularExpressions;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Manages Windows power plans via powercfg and inspects non-critical memory-heavy processes.
/// </summary>
public sealed partial class PerformanceService : IPerformanceService
{
    private static readonly HashSet<string> ProtectedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services",
        "lsass", "svchost", "dwm", "explorer", "fontdrvhost", "sihost", "PCMan"
    };

    [GeneratedRegex(@"GUID:\s*([0-9a-fA-F-]{36})\s*\(([^)]+)\)(\s*\*)?")]
    private static partial Regex PowerPlanRegex();

    public async Task<IReadOnlyList<PowerPlanInfo>> GetPowerPlansAsync(CancellationToken cancellationToken = default)
    {
        string output = await RunPowerCfgAsync("/list", cancellationToken);
        var plans = new List<PowerPlanInfo>();

        foreach (Match match in PowerPlanRegex().Matches(output))
        {
            string guid = match.Groups[1].Value;
            string name = match.Groups[2].Value.Trim();
            bool isActive = !string.IsNullOrWhiteSpace(match.Groups[3].Value);
            plans.Add(new PowerPlanInfo(guid, name, isActive));
        }

        return plans;
    }

    public async Task<bool> SetActivePowerPlanAsync(string guid, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(guid, out _))
        {
            return false;
        }

        string output = await RunPowerCfgAsync($"/setactive {guid}", cancellationToken);
        return !output.Contains("Invalid", StringComparison.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<ProcessInfoItem>> GetTopMemoryProcessesAsync(int maxCount = 20, CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<ProcessInfoItem>>(() =>
        {
            var items = new List<ProcessInfoItem>();
            foreach (Process proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (ProtectedProcesses.Contains(proc.ProcessName) || proc.Id <= 4)
                    {
                        continue;
                    }

                    double memMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
                    items.Add(new ProcessInfoItem(proc.Id, proc.ProcessName, memMb));
                }
                catch
                {
                    // Access denied for protected system processes.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            return items
                .OrderByDescending(p => p.MemoryMb)
                .Take(maxCount)
                .ToList();
        }, cancellationToken);
    }

    public bool TryTerminateProcess(int pid, out string message)
    {
        try
        {
            using Process proc = Process.GetProcessById(pid);
            if (ProtectedProcesses.Contains(proc.ProcessName))
            {
                message = $"Protected process '{proc.ProcessName}' cannot be terminated.";
                return false;
            }

            string name = proc.ProcessName;
            proc.Kill(entireProcessTree: true);
            message = $"Terminated {name} (PID {pid}).";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Could not terminate PID {pid}: {ex.Message}";
            return false;
        }
    }

    public bool TrySetProcessPriority(int pid, ProcessPriorityClass priority, out string message)
    {
        try
        {
            using Process proc = Process.GetProcessById(pid);
            if (ProtectedProcesses.Contains(proc.ProcessName) || priority == ProcessPriorityClass.RealTime)
            {
                message = "Cannot change priority for protected process or RealTime.";
                return false;
            }

            proc.PriorityClass = priority;
            message = $"Set {proc.ProcessName} priority to {priority}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Priority update failed: {ex.Message}";
            return false;
        }
    }

    public bool TryTrimProcessMemory(int pid, out string message)
    {
        try
        {
            using Process proc = Process.GetProcessById(pid);
            bool ok = SetProcessWorkingSetSize(proc.Handle, (nint)(-1), (nint)(-1));
            message = ok ? $"Trimmed working set for {proc.ProcessName}." : "Trim failed.";
            return ok;
        }
        catch (Exception ex)
        {
            message = $"Trim failed: {ex.Message}";
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr proc, nint min, nint max);

    public bool TryOpenProcessLocation(int pid, out string message)
    {
        try
        {
            using Process proc = Process.GetProcessById(pid);
            string? path = proc.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(path))
            {
                message = "Executable path unavailable.";
                return false;
            }

            Process.Start("explorer.exe", $"/select,\"{path}\"");
            message = $"Opened folder for {proc.ProcessName}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Open location failed: {ex.Message}";
            return false;
        }
    }

    private static async Task<string> RunPowerCfgAsync(string arguments, CancellationToken ct)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "powercfg.exe",
                    Arguments = arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            string stdout = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0 ? stdout : $"Invalid: exit code {process.ExitCode}";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return $"Invalid: {ex.Message}";
        }
    }
}
