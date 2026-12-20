using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements thermal CPU capping, Win32 RAM working-set trimming, safe non-Windows task killing, and temp cache cleanup.
/// </summary>
public sealed class OptimizationService : IOptimizationService
{
    private const string SubProcessorGuid = "54533251-82be-4824-96c1-47b60b740d00";
    private const string ProcThrottleMinGuid = "893dee8e-2bef-41e0-89c6-b55d0929964c";
    private const string ProcThrottleMaxGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";
    private const string CoreParkingMinGuid = "0cc5b647-c1df-4637-891a-dec35c318583";
    private const string SystemCoolingPolicyGuid = "94d3a615-a899-4ac5-ae2b-e4d8f634367f";

    /// <summary>Windows defaults used only when the live values cannot be read.</summary>
    private const int DefaultCpuMaxStatePercent = 100;
    private const int DefaultCpuMinStatePercent = 5;
    private const int DefaultCoreParkingMinPercent = 10;
    private const int DefaultCoolingPolicyIndex = 1;

    /// <summary>Upper bound for one powercfg invocation so a hung child cannot stall the caller forever.</summary>
    internal const int PowerCfgTimeoutSeconds = 20;

    private readonly string _targetScheme;
    private readonly bool _activateSchemeOnApply;
    private readonly object _baselineLock = new();
    private ProcessorPowerBaseline? _capturedBaseline;
    private bool _maxCapModified;
    private bool _minStateModified;
    private bool _coreParkingModified;
    private bool _coolingPolicyModified;

    internal sealed record ProcessorPowerBaseline(
        (int Ac, int Dc) MaxState,
        (int Ac, int Dc) MinState,
        (int Ac, int Dc) CoreParkingMin,
        (int Ac, int Dc) CoolingPolicy);

    public OptimizationService(string targetScheme = "SCHEME_CURRENT", bool activateSchemeOnApply = true)
    {
        _targetScheme = string.IsNullOrWhiteSpace(targetScheme) ? "SCHEME_CURRENT" : targetScheme.Trim();
        _activateSchemeOnApply = activateSchemeOnApply;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    public async Task<bool> SetMaxCpuStateAsync(int maxPercent, CancellationToken cancellationToken = default)
    {
        int clamped = SystemMetricsHelper.ClampCpuCapPercent(maxPercent);
        await EnsureProcessorBaselineAsync(cancellationToken);
        bool acOk = await RunPowerCfgAsync(
            $"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {clamped}",
            cancellationToken);
        bool dcOk = await RunPowerCfgAsync(
            $"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {clamped}",
            cancellationToken);
        bool applyOk = await ActivateTargetSchemeIfNeededAsync(cancellationToken);

        if (acOk || dcOk)
        {
            lock (_baselineLock)
            {
                _maxCapModified = true;
            }
        }

        return acOk && dcOk && applyOk;
    }

    public async Task<bool> SetGamingStabilityModeAsync(bool enable, CancellationToken cancellationToken = default)
    {
        // Turning the mode off must restore pre-PCMan processor settings; hardcoded values would leave
        // the machine capped at 85% or alter the user's core-parking floor after the game exits.
        ProcessorPowerBaseline baseline = await EnsureProcessorBaselineAsync(cancellationToken);
        (int minAc, int minDc) = enable ? (85, 85) : baseline.MinState;
        (int maxAc, int maxDc) = enable ? (100, 100) : baseline.MaxState;
        (int coresAc, int coresDc) = enable ? (100, 100) : baseline.CoreParkingMin;

        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {minAc}", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {minDc}", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {maxAc}", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {maxDc}", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {coresAc}", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {coresDc}", cancellationToken);
        bool r4 = await ActivateTargetSchemeIfNeededAsync(cancellationToken);

        lock (_baselineLock)
        {
            if (enable)
            {
                if (ac1 || dc1) _minStateModified = true;
                if (ac2 || dc2) _maxCapModified = true;
                if (ac3 || dc3) _coreParkingModified = true;
            }
            else if (ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && r4)
            {
                _minStateModified = false;
                _maxCapModified = false;
                _coreParkingModified = false;
            }
        }

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && r4;
    }

    public async Task<bool> SetSilentCoolModeAsync(CancellationToken cancellationToken = default)
    {
        // Cap at 85% (disables hot Turbo Boost), allow idle down to 5%, and set Passive Cooling Policy (0) to quiet the fan.
        await EnsureProcessorBaselineAsync(cancellationToken);

        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} 85", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} 85", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool ac4 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} 0", cancellationToken);
        bool dc4 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} 0", cancellationToken);
        bool r5 = await ActivateTargetSchemeIfNeededAsync(cancellationToken);

        lock (_baselineLock)
        {
            if (ac1 || dc1) _minStateModified = true;
            if (ac2 || dc2) _maxCapModified = true;
            if (ac3 || dc3) _coreParkingModified = true;
            if (ac4 || dc4) _coolingPolicyModified = true;
        }

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && ac4 && dc4 && r5;
    }

    public async Task<bool> SetActiveCoolDownModeAsync(CancellationToken cancellationToken = default)
    {
        // Active Cooling Policy (1 = spin fan earlier) + 70% CPU cap + balanced core parking to cool the laptop down fast.
        await EnsureProcessorBaselineAsync(cancellationToken);

        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} 5", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} 70", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} 70", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} 10", cancellationToken);
        bool ac4 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} 1", cancellationToken);
        bool dc4 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} 1", cancellationToken);
        bool r5 = await ActivateTargetSchemeIfNeededAsync(cancellationToken);

        lock (_baselineLock)
        {
            if (ac1 || dc1) _minStateModified = true;
            if (ac2 || dc2) _maxCapModified = true;
            if (ac3 || dc3) _coreParkingModified = true;
            if (ac4 || dc4) _coolingPolicyModified = true;
        }

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && ac4 && dc4 && r5;
    }

    public async Task<bool> SetProcessorStateRangeAsync(
        int minPercent,
        int maxPercent,
        bool activeCooling,
        CancellationToken cancellationToken = default)
    {
        await EnsureProcessorBaselineAsync(cancellationToken);

        int clampedMin = Math.Clamp(minPercent, 5, 100);
        int clampedMax = Math.Clamp(maxPercent, Math.Max(50, clampedMin), 100);
        int minCores = clampedMin >= 80 ? 100 : 10;
        int coolingIndex = activeCooling ? 1 : 0;

        bool ac1 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {clampedMin}", cancellationToken);
        bool dc1 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {clampedMin}", cancellationToken);
        bool ac2 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {clampedMax}", cancellationToken);
        bool dc2 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {clampedMax}", cancellationToken);
        bool ac3 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {minCores}", cancellationToken);
        bool dc3 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {minCores}", cancellationToken);
        bool ac4 = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} {coolingIndex}", cancellationToken);
        bool dc4 = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} {coolingIndex}", cancellationToken);
        bool r5 = await ActivateTargetSchemeIfNeededAsync(cancellationToken);

        lock (_baselineLock)
        {
            if (ac1 || dc1) _minStateModified = true;
            if (ac2 || dc2) _maxCapModified = true;
            if (ac3 || dc3) _coreParkingModified = true;
            if (ac4 || dc4) _coolingPolicyModified = true;
        }

        return ac1 && dc1 && ac2 && dc2 && ac3 && dc3 && ac4 && dc4 && r5;
    }

    /// <summary>
    /// Writes back the AC/DC processor power settings captured before the first modification was applied,
    /// so a cap or cooling profile set by PCMan never outlives the guard or session that applied it.
    /// </summary>
    public async Task<bool> RestoreCpuCapAsync(CancellationToken cancellationToken = default)
    {
        bool restoreMax, restoreMin, restoreCores, restoreCooling;
        lock (_baselineLock)
        {
            restoreMax = _maxCapModified;
            restoreMin = _minStateModified;
            restoreCores = _coreParkingModified;
            restoreCooling = _coolingPolicyModified;
        }

        if (!restoreMax && !restoreMin && !restoreCores && !restoreCooling)
        {
            // Nothing was modified in this session, so there is nothing to restore and no reason to
            // touch a power scheme the user may have changed themselves.
            return true;
        }

        ProcessorPowerBaseline baseline = await EnsureProcessorBaselineAsync(cancellationToken);
        bool allOk = true;

        if (restoreMax)
        {
            bool dcOk = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {baseline.MaxState.Dc}", cancellationToken);
            bool acOk = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid} {baseline.MaxState.Ac}", cancellationToken);
            if (acOk && dcOk) { lock (_baselineLock) _maxCapModified = false; } else { allOk = false; }
        }

        if (restoreMin)
        {
            bool dcOk = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {baseline.MinState.Dc}", cancellationToken);
            bool acOk = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {ProcThrottleMinGuid} {baseline.MinState.Ac}", cancellationToken);
            if (acOk && dcOk) { lock (_baselineLock) _minStateModified = false; } else { allOk = false; }
        }

        if (restoreCores)
        {
            bool dcOk = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {baseline.CoreParkingMin.Dc}", cancellationToken);
            bool acOk = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {CoreParkingMinGuid} {baseline.CoreParkingMin.Ac}", cancellationToken);
            if (acOk && dcOk) { lock (_baselineLock) _coreParkingModified = false; } else { allOk = false; }
        }

        if (restoreCooling)
        {
            bool dcOk = await RunPowerCfgAsync($"/setdcvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} {baseline.CoolingPolicy.Dc}", cancellationToken);
            bool acOk = await RunPowerCfgAsync($"/setacvalueindex {_targetScheme} {SubProcessorGuid} {SystemCoolingPolicyGuid} {baseline.CoolingPolicy.Ac}", cancellationToken);
            if (acOk && dcOk) { lock (_baselineLock) _coolingPolicyModified = false; } else { allOk = false; }
        }

        bool applyOk = await ActivateTargetSchemeIfNeededAsync(cancellationToken);
        return allOk && applyOk;
    }

    private Task<bool> ActivateTargetSchemeIfNeededAsync(CancellationToken cancellationToken)
        => _activateSchemeOnApply
            ? RunPowerCfgAsync($"/setactive {_targetScheme}", cancellationToken)
            : Task.FromResult(true);

    /// <summary>
    /// Captures the live AC/DC processor subgroup settings once, before PCMan overwrites them.
    /// </summary>
    private async Task<ProcessorPowerBaseline> EnsureProcessorBaselineAsync(CancellationToken cancellationToken)
    {
        lock (_baselineLock)
        {
            if (_capturedBaseline is not null)
            {
                return _capturedBaseline;
            }
        }

        string subgroupOut = await RunPowerCfgCaptureAsync(
            $"/qh {_targetScheme} {SubProcessorGuid}",
            cancellationToken);

        (int Ac, int Dc) maxState;
        if (!string.IsNullOrWhiteSpace(subgroupOut))
        {
            maxState = ParsePowerCfgSettingBlockIndexes(
                subgroupOut, ProcThrottleMaxGuid, (DefaultCpuMaxStatePercent, DefaultCpuMaxStatePercent));
        }
        else
        {
            string maxOnlyOut = await RunPowerCfgCaptureAsync(
                $"/query {_targetScheme} {SubProcessorGuid} {ProcThrottleMaxGuid}",
                cancellationToken);
            maxState = ParsePowerCfgMaxStateIndexes(maxOnlyOut);
        }

        var baseline = new ProcessorPowerBaseline(
            MaxState: maxState,
            MinState: ParsePowerCfgSettingBlockIndexes(subgroupOut, ProcThrottleMinGuid, (DefaultCpuMinStatePercent, DefaultCpuMinStatePercent)),
            CoreParkingMin: ParsePowerCfgSettingBlockIndexes(subgroupOut, CoreParkingMinGuid, (DefaultCoreParkingMinPercent, DefaultCoreParkingMinPercent)),
            CoolingPolicy: ParsePowerCfgSettingBlockIndexes(subgroupOut, SystemCoolingPolicyGuid, (DefaultCoolingPolicyIndex, DefaultCoolingPolicyIndex)));

        lock (_baselineLock)
        {
            _capturedBaseline ??= baseline;
            return _capturedBaseline;
        }
    }

    /// <summary>
    /// Extracts the AC and DC setting indices for a specific setting GUID within <c>powercfg /qh</c> output.
    /// </summary>
    public static (int Ac, int Dc) ParsePowerCfgSettingBlockIndexes(
        string? powerCfgSubgroupOutput,
        string settingGuid,
        (int Ac, int Dc) fallback)
    {
        if (string.IsNullOrWhiteSpace(powerCfgSubgroupOutput) || string.IsNullOrWhiteSpace(settingGuid))
        {
            return fallback;
        }

        var blockLines = new List<string>();
        bool inBlock = false;

        foreach (string line in powerCfgSubgroupOutput.Split('\n'))
        {
            if (!inBlock)
            {
                if (line.Contains(settingGuid, StringComparison.OrdinalIgnoreCase))
                {
                    inBlock = true;
                    blockLines.Add(line);
                }
                continue;
            }

            string? lineGuid = DiagnosticLogHelper.ParseImportedPowerSchemeGuid(line);
            if (lineGuid is not null && !lineGuid.Equals(settingGuid, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            blockLines.Add(line);
        }

        if (blockLines.Count == 0)
        {
            return fallback;
        }

        return ParseHexPairWithFallback(string.Join('\n', blockLines), fallback);
    }

    /// <summary>
    /// Extracts the AC and DC Maximum Processor State percentages from <c>powercfg /query</c> output.
    /// powercfg prints the two current indices last in the setting block, so the final two hex values are
    /// used; that keeps the parse independent of the localized "Current AC/DC Power Setting Index" labels.
    /// Falls back to the Windows default when the block cannot be read.
    /// </summary>
    public static (int Ac, int Dc) ParsePowerCfgMaxStateIndexes(string? powerCfgQueryOutput)
        => ParseHexPairWithFallback(powerCfgQueryOutput, (DefaultCpuMaxStatePercent, DefaultCpuMaxStatePercent));

    private static (int Ac, int Dc) ParseHexPairWithFallback(string? output, (int Ac, int Dc) fallback)
    {
        var found = new List<int>();
        if (!string.IsNullOrWhiteSpace(output))
        {
            foreach (string token in output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (int.TryParse(token[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value) &&
                    value is >= 0 and <= 100)
                {
                    found.Add(value);
                }
            }
        }

        return found.Count >= 2
            ? (found[^2], found[^1])
            : fallback;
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

    public static bool ShouldSkipWorkingSetTrim(
        string? processName,
        int pid,
        int currentProcessId,
        int foregroundProcessId)
        => pid <= 4 ||
           pid == foregroundProcessId ||
           DiagnosticLogHelper.IsProtectedProcess(processName, pid, currentProcessId);

    public Task<double> FlushRamAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            long beforeBytes = 0;
            long afterBytes = 0;
            int foregroundPid = GetForegroundProcessId();

            foreach (Process proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    // Never trim Windows-critical processes, PCMan itself, or the app the user is working in.
                    if (ShouldSkipWorkingSetTrim(proc.ProcessName, proc.Id, Environment.ProcessId, foregroundPid))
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
            int foregroundPid = GetForegroundProcessId();

            foreach (Process proc in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (proc.Id <= 4 || proc.Id == Environment.ProcessId || proc.Id == foregroundPid)
                    {
                        continue;
                    }

                    string? exePath = proc.MainModule?.FileName;
                    if (!DiagnosticLogHelper.IsSafeBloatTarget(proc.ProcessName, exePath, includeAiAndHeavyApps, windowsDir))
                    {
                        continue;
                    }

                    // Graceful close for apps with a visible main window so unsaved user work is never destroyed.
                    if (proc.MainWindowHandle != IntPtr.Zero)
                    {
                        if (proc.CloseMainWindow() && proc.WaitForExit(1200))
                        {
                            killedCount++;
                        }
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
        var tempDirs = new[]
        {
            Path.GetTempPath(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")
        };

        return ClearTempCachesCoreAsync(tempDirs, cancellationToken);
    }

    internal Task<(double FreedMb, int FilesDeleted)> ClearTempCachesCoreAsync(
        IEnumerable<string> tempDirs,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            long bytesFreed = 0;
            int filesDeleted = 0;

            foreach (string dir in tempDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                try
                {
                    // Directory.EnumerateFiles(RecurseSubdirectories: true) follows junctions and directory
                    // symlinks, so a reparse point inside %TEMP% would delete files outside the temp roots.
                    foreach (string file in DiagnosticLogHelper.EnumerateFilesNoReparseFollow(dir, "*", cancellationToken))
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
            $"CPU Cap: {maxCpuPercent}% ({(thermalOk ? "OK" : "FAILED")}) | " +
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

    private static int GetForegroundProcessId()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
            {
                return -1;
            }

            return GetWindowThreadProcessId(window, out uint pid) == 0 ? -1 : (int)pid;
        }
        catch
        {
            return -1;
        }
    }

    private static async Task<bool> RunPowerCfgAsync(string arguments, CancellationToken ct)
    {
        (int exitCode, _, _) = await ExecuteProcessWithTimeoutAsync(CreatePowerCfgStartInfo(arguments), ct, PowerCfgTimeoutSeconds);
        return exitCode == 0;
    }

    private static async Task<string> RunPowerCfgCaptureAsync(string arguments, CancellationToken ct)
    {
        (int exitCode, string stdOut, _) = await ExecuteProcessWithTimeoutAsync(CreatePowerCfgStartInfo(arguments), ct, PowerCfgTimeoutSeconds);
        return exitCode == 0 ? stdOut : string.Empty;
    }

    internal static Task<(int ExitCode, string StdOut, string StdErr)> RunPowerCfgCommandAsync(
        IReadOnlyList<string> argumentList,
        CancellationToken ct,
        int timeoutSeconds = PowerCfgTimeoutSeconds)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powercfg.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in argumentList)
        {
            psi.ArgumentList.Add(arg);
        }

        return ExecuteProcessWithTimeoutAsync(psi, ct, timeoutSeconds);
    }

    internal static async Task<(int ExitCode, string StdOut, string StdErr)> ExecuteProcessWithTimeoutAsync(
        ProcessStartInfo startInfo,
        CancellationToken ct,
        int timeoutSeconds = PowerCfgTimeoutSeconds)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return (-1, string.Empty, string.Empty);
            }

            // Drain both pipes while waiting: redirected-but-unread pipes block a chatty child.
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            try
            {
                await process.WaitForExitAsync(linkedCts.Token);
            }
            catch (OperationCanceledException)
            {
                // Cancelled or timed out: kill the child tree so powercfg never runs orphaned.
                TryKillProcessTree(process);
                ct.ThrowIfCancellationRequested();
                return (-2, string.Empty, "Timed out waiting for child process.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            return (process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }

    private static ProcessStartInfo CreatePowerCfgStartInfo(string arguments) => new()
    {
        FileName = "powercfg.exe",
        Arguments = arguments,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Already exited, or access denied.
        }
    }
}
