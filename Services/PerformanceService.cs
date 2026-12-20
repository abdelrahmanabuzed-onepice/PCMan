using System.Diagnostics;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Manages Windows power plans via powercfg and inspects non-critical memory-heavy processes.
/// </summary>
public sealed class PerformanceService : IPerformanceService
{
    public async Task<IReadOnlyList<PowerPlanInfo>> GetPowerPlansAsync(CancellationToken cancellationToken = default)
    {
        string output = await RunPowerCfgAsync("/list", cancellationToken);
        return DiagnosticLogHelper.ParsePowerPlans(output);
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
                    if (DiagnosticLogHelper.IsProtectedProcess(proc.ProcessName, proc.Id, Environment.ProcessId))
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
            if (DiagnosticLogHelper.IsProtectedProcess(proc.ProcessName, pid, Environment.ProcessId))
            {
                message = $"Protected process '{proc.ProcessName}' cannot be terminated.";
                return false;
            }

            string name = proc.ProcessName;
            if (proc.MainWindowHandle != IntPtr.Zero && proc.CloseMainWindow() && proc.WaitForExit(750))
            {
                message = $"Closed {name} (PID {pid}).";
                return true;
            }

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
            if (DiagnosticLogHelper.IsProtectedProcess(proc.ProcessName, pid, Environment.ProcessId) || priority == ProcessPriorityClass.RealTime)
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
            if (DiagnosticLogHelper.IsProtectedProcess(proc.ProcessName, pid, Environment.ProcessId))
            {
                message = $"Protected process '{proc.ProcessName}' cannot be trimmed.";
                return false;
            }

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

    public bool TrySetAffinityLeaveTwoCores(int pid, out string message)
    {
        try
        {
            int cores = Environment.ProcessorCount;
            if (cores <= 2)
            {
                message = "CPU has 2 or fewer logical cores; skipping affinity limit.";
                return false;
            }

            using Process proc = Process.GetProcessById(pid);
            if (DiagnosticLogHelper.IsProtectedProcess(proc.ProcessName, pid, Environment.ProcessId))
            {
                message = $"Protected process '{proc.ProcessName}' cannot be modified.";
                return false;
            }

            int allowedCores = Math.Min(62, cores - 2);
            long mask = (1L << allowedCores) - 1;
            proc.ProcessorAffinity = (IntPtr)mask;
            message = $"Assigned {proc.ProcessName} to {allowedCores}/{cores} cores (2 cores reserved for Windows).";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Affinity update failed: {ex.Message}";
            return false;
        }
    }

    private static async Task<string> RunPowerCfgAsync(string arguments, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powercfg.exe",
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        (int exitCode, string stdOut, string stdErr) = await OptimizationService.ExecuteProcessWithTimeoutAsync(psi, ct);
        if (exitCode == 0)
        {
            return stdOut;
        }

        string detail = string.IsNullOrWhiteSpace(stdErr) ? $"exit code {exitCode}" : stdErr.Trim();
        return $"Invalid: {DiagnosticLogHelper.SanitizeLogText(detail)}";
    }
}
