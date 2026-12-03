using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements thermal CPU capping, Win32 RAM working-set trimming, safe non-Windows task killing, and temp cache cleanup.
/// </summary>
public sealed partial class OptimizationService : IOptimizationService
{
    private const string SubProcessorGuid = "54533251-82be-4824-96c1-47b60b740d00";
    private const string ProcThrottleMinGuid = "893dee8e-2bef-41e0-89c6-b55d0929964c";
    private const string ProcThrottleMaxGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";
    private const string CoreParkingMinGuid = "0cc5b647-c1df-4637-891a-dec35c318583";
    private const string SystemCoolingPolicyGuid = "94d3a615-a899-4ac5-ae2b-e4d8f634367f";

    // Curated non-Windows background apps, updaters, overlays, and heavy browsers safe to close during optimization.
    private static readonly HashSet<string> NonWindowsBloatTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        "OneDrive", "Teams", "ms-teams", "Spotify", "Discord", "Telegram", "WhatsApp",
        "AdobeIPCBroker", "CCXProcess", "Creative Cloud", "AdobeUpdateService",
        "GoogleUpdate", "MicrosoftEdgeUpdate", "steamwebhelper", "EpicWebHelper",
        "YourPhone", "PhoneExperienceHost", "Widgets", "WidgetService", "GameBar",
        "Cortana", "opera", "brave", "chrome", "msedge", "firefox"
    };

    // Optional AI & heavy desktop apps closed only when the user explicitly opts in.
    private static readonly HashSet<string> HeavyAiAndDevTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        "llama-server", "LM Studio", "ollama", "ollama app", "Manus", "Antigravity", "language_server"
    };

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public async Task<bool> SetMaxCpuStateAsync(int maxPercent, CancellationToken cancellationToken = default)
    {
        int clamped = Math.Clamp(maxPercent, 50, 100);
        bool acOk = await RunPowerCfgAsync(
            $"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} {clamped}",
            cancellationToken);
        bool dcOk = await RunPowerCfgAsync(
            $"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} {clamped}",
            cancellationToken);
        bool applyOk = await RunPowerCfgAsync("/setactive SCHEME_CURRENT", cancellationToken);

        return acOk && dcOk && applyOk;
    }

    public async Task<bool> SetGamingStabilityModeAsync(bool enable, CancellationToken cancellationToken = default)
    {
        int minCpu = enable ? 85 : 5;
        int maxCpu = enable ? 100 : 85;
        int minCores = enable ? 100 : 10;

        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} {minCpu}", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} {minCpu}", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} {maxCpu}", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} {maxCpu}", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} {minCores}", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} {minCores}", cancellationToken);
        bool r4 = await RunPowerCfgAsync("/setactive SCHEME_CURRENT", cancellationToken);

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && r4;
    }

    public async Task<bool> SetSilentCoolModeAsync(CancellationToken cancellationToken = default)
    {
        // Cap at 85% (disables hot Turbo Boost), allow idle down to 5%, and set Passive Cooling Policy (0) to quiet the fan.
        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} 85", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} 85", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool ac4 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {SystemCoolingPolicyGuid} 0", cancellationToken);
        bool dc4 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {SystemCoolingPolicyGuid} 0", cancellationToken);
        bool r5 = await RunPowerCfgAsync("/setactive SCHEME_CURRENT", cancellationToken);

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && ac4 && dc4 && r5;
    }

    public async Task<bool> SetActiveCoolDownModeAsync(CancellationToken cancellationToken = default)
    {
        // Active Cooling Policy (1 = spin fan earlier) + 70% CPU cap + balanced core parking to cool the laptop down fast.
        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} 70", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {ProcThrottleMaxGuid} 70", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool ac4 = await RunPowerCfgAsync($"/setacvalueindex SCHEME_CURRENT {SubProcessorGuid} {SystemCoolingPolicyGuid} 1", cancellationToken);
        bool dc4 = await RunPowerCfgAsync($"/setdcvalueindex SCHEME_CURRENT {SubProcessorGuid} {SystemCoolingPolicyGuid} 1", cancellationToken);
        bool r5 = await RunPowerCfgAsync("/setactive SCHEME_CURRENT", cancellationToken);

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && ac4 && dc4 && r5;
    }

    public Task<(bool Success, string Message)> TrySetBiosFanAlwaysOnAsync(bool enable, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            string targetValue = enable ? "Enable" : "Disable";

            try
            {
                using var cls = new ManagementClass(@"\\.\root\HP\InstrumentedBIOS:HP_BIOSSettingInterface");
                foreach (ManagementObject instance in cls.GetInstances())
                {
                    using (instance)
                    {
                        using ManagementBaseObject inParams = instance.GetMethodParameters("SetBIOSSetting");
                        inParams["Name"] = "Fan Always On while on AC Power";
                        inParams["Value"] = targetValue;
                        inParams["Password"] = string.Empty;

                        using ManagementBaseObject outParams = instance.InvokeMethod("SetBIOSSetting", inParams, null);
                        uint ret = Convert.ToUInt32(outParams?["Return"] ?? 99);
                        if (ret == 0)
                        {
                            return (true, $"HP BIOS updated: 'Fan Always On while on AC Power' = {targetValue}.");
                        }

                        return (false, $"HP BIOS returned code {ret} (BIOS password may be set or setting differs; toggle in F10 BIOS).");
                    }
                }
            }
            catch
            {
                // Not an HP system or InstrumentedBIOS WMI unavailable.
            }

            return (false, "OEM WMI BIOS Fan setting not exposed on this board. Enable 'Fan Always On' in BIOS (F10/F2).");
        }, cancellationToken);
    }

    public Task<double> FlushRamAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            long beforeBytes = 0;
            long afterBytes = 0;

            foreach (Process proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (proc.Id <= 4)
                    {
                        continue;
                    }

                    beforeBytes += proc.WorkingSet64;
                    EmptyWorkingSet(proc.Handle);
                    proc.Refresh();
                    afterBytes += proc.WorkingSet64;
                }
                catch
                {
                    // Skip protected/system processes where handle access is denied.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            double freedMb = Math.Max(0, (beforeBytes - afterBytes) / (1024.0 * 1024.0));
            return Math.Round(freedMb, 1);
        }, cancellationToken);
    }

    public Task<int> KillNonWindowsBloatAsync(bool includeAiAndHeavyApps = false, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            int killedCount = 0;
            string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            foreach (Process proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (proc.Id <= 4 || proc.Id == Environment.ProcessId)
                    {
                        continue;
                    }

                    bool isTarget = NonWindowsBloatTargets.Contains(proc.ProcessName) ||
                                    (includeAiAndHeavyApps && HeavyAiAndDevTargets.Contains(proc.ProcessName));
                    if (!isTarget)
                    {
                        continue;
                    }

                    // Double-check executable is not inside C:\Windows\System32
                    string? exePath = proc.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exePath) &&
                        exePath.StartsWith(Path.Combine(windowsDir, "System32"), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    proc.Kill(entireProcessTree: true);
                    killedCount++;
                }
                catch
                {
                    // Ignore processes that already exited or cannot be accessed.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            return killedCount;
        }, cancellationToken);
    }

    public Task<(double FreedMb, int FilesDeleted)> ClearTempCachesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            long bytesFreed = 0;
            int filesDeleted = 0;

            var tempDirs = new[]
            {
                Path.GetTempPath(),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")
            };

            var enumOptions = new System.IO.EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true
            };

            foreach (string dir in tempDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir, "*", enumOptions))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var info = new FileInfo(file);
                            long size = info.Length;
                            info.Delete();
                            bytesFreed += size;
                            filesDeleted++;
                        }
                        catch
                        {
                            // Skip files currently locked by active applications.
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Skip inaccessible temp directories.
                }
            }

            return (Math.Round(bytesFreed / (1024.0 * 1024.0), 1), filesDeleted);
        }, cancellationToken);
    }

    public async Task<OptimizationReport> RunSmartOptimizeAsync(int maxCpuPercent = 85, CancellationToken cancellationToken = default)
    {
        bool thermalOk = await SetMaxCpuStateAsync(maxCpuPercent, cancellationToken);
        int killed = await KillNonWindowsBloatAsync(includeAiAndHeavyApps: false, cancellationToken);
        var (cacheMb, filesDeleted) = await ClearTempCachesAsync(cancellationToken);
        double ramFreedMb = await FlushRamAsync(cancellationToken);

        string summary =
            $"CPU Cap: {maxCpuPercent}% ({(thermalOk ? "OK" : "Skipped")}) | " +
            $"RAM Freed: {ramFreedMb:0.0} MB | " +
            $"Apps Closed: {killed} | " +
            $"Cache Cleaned: {cacheMb:0.0} MB ({filesDeleted} files)";

        return new OptimizationReport(
            ThermalCapApplied: thermalOk,
            MaxCpuPercent: maxCpuPercent,
            RamFreedMb: ramFreedMb,
            ProcessesKilled: killed,
            CacheFreedMb: cacheMb,
            TempFilesDeleted: filesDeleted,
            SummaryText: summary);
    }

    private static async Task<bool> RunPowerCfgAsync(string arguments, CancellationToken ct)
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
            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
