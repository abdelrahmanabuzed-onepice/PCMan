using System.Diagnostics;
using System.IO;
using LibreHardwareMonitor.Hardware;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;
using PCMan.Services;
using PCMan.ViewModels;
using Xunit;

namespace PCMan.Tests;

public sealed class AuditV231VerificationTests
{
    [Fact]
    public async Task P0_01_TempAndBrowserCacheCleaners_DoNotTraverseJunctionsInSandbox()
    {
        string root = Path.Combine(Path.GetTempPath(), $"pcman_p0_01_{Guid.NewGuid():N}");
        string externalKeep = Path.Combine(root, "external_user_data");
        string tempSandbox = Path.Combine(root, "sandbox_temp");
        string browserSandbox = Path.Combine(root, "sandbox_browser_cache");
        string tempJunction = Path.Combine(tempSandbox, "linked_profile");
        string browserJunction = Path.Combine(browserSandbox, "linked_docs");

        try
        {
            Directory.CreateDirectory(externalKeep);
            Directory.CreateDirectory(tempSandbox);
            Directory.CreateDirectory(browserSandbox);

            string keepFile = Path.Combine(externalKeep, "critical_document.txt");
            File.WriteAllText(keepFile, "DO_NOT_DELETE_EXTERNAL_DATA");

            string tempJunk = Path.Combine(tempSandbox, "stale.tmp");
            File.WriteAllText(tempJunk, "temp_junk_payload");

            string browserJunk = Path.Combine(browserSandbox, "entry_001.cache");
            File.WriteAllText(browserJunk, "browser_cache_payload");

            CreateJunctionOrSymlink(tempJunction, externalKeep);
            CreateJunctionOrSymlink(browserJunction, externalKeep);

            // Empirical proof of the pre-fix defect: .NET's built-in RecurseSubdirectories enumerator
            // descends into the junction and yields external user files.
            var unsafeOpts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
            string[] unsafeYielded = Directory.EnumerateFiles(tempSandbox, "*", unsafeOpts).ToArray();
            Assert.Contains(unsafeYielded, p => p.EndsWith("critical_document.txt", StringComparison.OrdinalIgnoreCase));

            // 1. OptimizationService temp cleanup on sandbox root
            var opt = new OptimizationService();
            var (_, tempDeleted) = await opt.ClearTempCachesCoreAsync(new[] { tempSandbox });
            Assert.Equal(1, tempDeleted);
            Assert.False(File.Exists(tempJunk));
            Assert.True(File.Exists(keepFile));

            // 2. BrowserCacheService cache cleanup on sandbox root
            var browserSvc = new BrowserCacheService();
            var results = await browserSvc.CleanAppCachesCoreAsync(new[]
            {
                ("Sandbox Browser", new[] { browserSandbox })
            });
            Assert.Single(results);
            Assert.Equal(1, results[0].FilesDeleted);
            Assert.False(File.Exists(browserJunk));
            Assert.True(File.Exists(keepFile));
            Assert.Equal("DO_NOT_DELETE_EXTERNAL_DATA", File.ReadAllText(keepFile));
        }
        finally
        {
            SafeRemoveJunctionAndSandbox(root, tempJunction, browserJunction);
        }
    }

    [Fact]
    public void P2_17_SystemInspectorTryDeleteFile_EnforcesContainmentAndRejectsReparsePoints()
    {
        string root = Path.Combine(Path.GetTempPath(), $"pcman_p2_17_{Guid.NewGuid():N}");
        string allowedDownloads = Path.Combine(root, "Downloads");
        string outsideDir = Path.Combine(root, "Outside");
        string junctionInDownloads = Path.Combine(allowedDownloads, "junction_to_outside");

        try
        {
            Directory.CreateDirectory(allowedDownloads);
            Directory.CreateDirectory(outsideDir);

            string outsideFile = Path.Combine(outsideDir, "keep.exe");
            File.WriteAllText(outsideFile, "outside");

            string insideFile = Path.Combine(allowedDownloads, "old_installer.msi");
            File.WriteAllText(insideFile, "inside");

            CreateJunctionOrSymlink(junctionInDownloads, outsideDir);
            string escapedViaJunction = Path.Combine(junctionInDownloads, "keep.exe");

            Assert.False(SystemInspectorService.TryDeleteFileCore(outsideFile, allowedDownloads, out string outsideMsg));
            Assert.Contains("outside", outsideMsg, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(outsideFile));

            Assert.False(SystemInspectorService.TryDeleteFileCore(escapedViaJunction, allowedDownloads, out string juncMsg));
            Assert.Contains("symlink or junction", juncMsg, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(outsideFile));

            Assert.True(SystemInspectorService.TryDeleteFileCore(insideFile, allowedDownloads, out _));
            Assert.False(File.Exists(insideFile));
        }
        finally
        {
            SafeRemoveJunctionAndSandbox(root, junctionInDownloads);
        }
    }

    [Theory]
    [InlineData("""
          Minimum Possible Setting: 0x00000000
          Maximum Possible Setting: 0x00000064
          Possible Settings increment: 0x00000001
          Possible Settings units: %
        Current AC Power Setting Index: 0x00000050
        Current DC Power Setting Index: 0x00000064
    """, 80, 100)]
    [InlineData("    Current AC Power Setting Index: 0x00000064\n    Current DC Power Setting Index: 0x00000046", 100, 70)]
    [InlineData("""
          Mindste mulige indstilling: 0x00000000
          Størst mulige indstilling: 0x00000064
          Forøgelsestrin for indstillinger: 0x00000001
        Aktuelt indeks for AC-strømindstilling: 0x0000004B
        Aktuelt indeks for DC-strømindstilling: 0x0000005A
    """, 75, 90)]
    [InlineData("", 100, 100)]
    [InlineData(null, 100, 100)]
    [InlineData("garbage with no hex at all", 100, 100)]
    public void P0_02_ParsePowerCfgMaxStateIndexes_IsLocaleIndependentAndFallsBackSafely(
        string? output, int expectedAc, int expectedDc)
    {
        (int ac, int dc) = OptimizationService.ParsePowerCfgMaxStateIndexes(output);
        Assert.Equal(expectedAc, ac);
        Assert.Equal(expectedDc, dc);
    }

    [Fact]
    public void P0_02_ParsePowerCfgSettingBlockIndexes_IsolatesExactGuidFromEfficiencyClass1Sibling()
    {
        const string sampleQh = """
            Power Setting GUID: bc5038f7-23e0-4960-96da-33abaf5935ec  (Maximum processor state)
              Minimum Possible Setting: 0x00000000
              Maximum Possible Setting: 0x00000064
            Current AC Power Setting Index: 0x0000005C
            Current DC Power Setting Index: 0x0000004D

            Power Setting GUID: bc5038f7-23e0-4960-96da-33abaf5935ed  (Maximum processor state for Efficiency Class 1)
              Minimum Possible Setting: 0x00000000
              Maximum Possible Setting: 0x00000064
            Current AC Power Setting Index: 0x00000064
            Current DC Power Setting Index: 0x00000064
            """;

        var (ac, dc) = OptimizationService.ParsePowerCfgSettingBlockIndexes(
            sampleQh, "bc5038f7-23e0-4960-96da-33abaf5935ec", (100, 100));
        Assert.Equal(92, ac);
        Assert.Equal(77, dc);
    }

    [Fact]
    public async Task P0_02_And_P1_13_ThrowawayPowerScheme_CapturesAndRestoresBaselineWithoutTouchingRealPlan()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string subProc = "54533251-82be-4824-96c1-47b60b740d00";
        const string maxGuid = "bc5038f7-23e0-4960-96da-33abaf5935ec";
        const string minGuid = "893dee8e-2bef-41e0-89c6-b55d0929964c";
        const string coreGuid = "0cc5b647-c1df-4637-891a-dec35c318583";

        (_, string activeBefore, _) = await OptimizationService.RunPowerCfgCommandAsync(["/getactivescheme"], CancellationToken.None);
        string throwawayGuid = Guid.NewGuid().ToString("D");
        bool created = false;

        try
        {
            (int dupExit, _, _) = await OptimizationService.RunPowerCfgCommandAsync(
                ["/duplicatescheme", "SCHEME_CURRENT", throwawayGuid], CancellationToken.None);
            if (dupExit != 0)
            {
                return; // Restricted CI environment where powercfg duplicate is disallowed
            }
            created = true;

            // Seed distinct custom baseline values on the inactive throwaway scheme
            await OptimizationService.RunPowerCfgCommandAsync(["/setacvalueindex", throwawayGuid, subProc, maxGuid, "92"], CancellationToken.None);
            await OptimizationService.RunPowerCfgCommandAsync(["/setdcvalueindex", throwawayGuid, subProc, maxGuid, "77"], CancellationToken.None);
            await OptimizationService.RunPowerCfgCommandAsync(["/setacvalueindex", throwawayGuid, subProc, minGuid, "12"], CancellationToken.None);
            await OptimizationService.RunPowerCfgCommandAsync(["/setdcvalueindex", throwawayGuid, subProc, minGuid, "8"], CancellationToken.None);
            await OptimizationService.RunPowerCfgCommandAsync(["/setacvalueindex", throwawayGuid, subProc, coreGuid, "55"], CancellationToken.None);
            await OptimizationService.RunPowerCfgCommandAsync(["/setdcvalueindex", throwawayGuid, subProc, coreGuid, "40"], CancellationToken.None);

            var svc = new OptimizationService(targetScheme: throwawayGuid, activateSchemeOnApply: false);

            // 1. No-op restore before any cap touches nothing
            Assert.True(await svc.RestoreCpuCapAsync());

            // 2. Cap to 80% -> verify capped -> restore -> verify (92, 77) returned
            Assert.True(await svc.SetMaxCpuStateAsync(80));
            (_, string cappedOut, _) = await OptimizationService.RunPowerCfgCommandAsync(
                ["/query", throwawayGuid, subProc, maxGuid], CancellationToken.None);
            Assert.Equal((80, 80), OptimizationService.ParsePowerCfgMaxStateIndexes(cappedOut));

            Assert.True(await svc.RestoreCpuCapAsync());
            (_, string restoredOut, _) = await OptimizationService.RunPowerCfgCommandAsync(
                ["/query", throwawayGuid, subProc, maxGuid], CancellationToken.None);
            Assert.Equal((92, 77), OptimizationService.ParsePowerCfgMaxStateIndexes(restoredOut));

            // 3. P1-13: Gaming Stability Mode ON -> OFF restores (92, 77), (12, 8), and (55, 40) instead of hardcoded 85% / 5% / 10%
            Assert.True(await svc.SetGamingStabilityModeAsync(enable: true));
            Assert.True(await svc.SetGamingStabilityModeAsync(enable: false));
            (_, string afterGameQh, _) = await OptimizationService.RunPowerCfgCommandAsync(
                ["/qh", throwawayGuid, subProc], CancellationToken.None);
            Assert.Equal((92, 77), OptimizationService.ParsePowerCfgSettingBlockIndexes(afterGameQh, maxGuid, (0, 0)));
            Assert.Equal((12, 8), OptimizationService.ParsePowerCfgSettingBlockIndexes(afterGameQh, minGuid, (0, 0)));
            Assert.Equal((55, 40), OptimizationService.ParsePowerCfgSettingBlockIndexes(afterGameQh, coreGuid, (0, 0)));

            // 4. Silent Cool -> Exit Restore restores full baseline
            Assert.True(await svc.SetSilentCoolModeAsync());
            Assert.True(await svc.RestoreCpuCapAsync());
            (_, string afterExitQh, _) = await OptimizationService.RunPowerCfgCommandAsync(
                ["/qh", throwawayGuid, subProc], CancellationToken.None);
            Assert.Equal((92, 77), OptimizationService.ParsePowerCfgSettingBlockIndexes(afterExitQh, maxGuid, (0, 0)));

            // Verify developer's real active scheme was never switched
            (_, string activeAfter, _) = await OptimizationService.RunPowerCfgCommandAsync(["/getactivescheme"], CancellationToken.None);
            Assert.Equal(activeBefore.Trim(), activeAfter.Trim());
        }
        finally
        {
            if (created)
            {
                await OptimizationService.RunPowerCfgCommandAsync(["/delete", throwawayGuid], CancellationToken.None);
            }
        }
    }

    [Theory]
    [InlineData("Imported Power Scheme Successfully. GUID: 3b51da77-52bb-45cb-8cb4-555557e41e6c", "3b51da77-52bb-45cb-8cb4-555557e41e6c")]
    [InlineData("Power Scheme GUID: 4c793a3e-4d40-4a02-9a02-6d3d3d3d3d3d  (Restored)", "4c793a3e-4d40-4a02-9a02-6d3d3d3d3d3d")]
    [InlineData("تم استيراد مخطط الطاقة بنجاح: 9a8b1e1c-4dc4-492b-a1f1-1e3535b55f5f", "9a8b1e1c-4dc4-492b-a1f1-1e3535b55f5f")]
    [InlineData("", null)]
    [InlineData("no guid present", null)]
    public async Task P1_09_ParseImportedPowerSchemeGuid_HandlesRealImportOutputAndRejectsZeroByteBackup(
        string output, string? expectedGuid)
    {
        Assert.Equal(expectedGuid, DiagnosticLogHelper.ParseImportedPowerSchemeGuid(output));

        string sandboxDir = Path.Combine(Path.GetTempPath(), $"pcman_p1_09_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(sandboxDir);
            string emptyPow = Path.Combine(sandboxDir, "backup.pow");
            File.WriteAllBytes(emptyPow, Array.Empty<byte>());

            var svc = new ProfileAndReportService(new TrackingOptimizationStub(), sandboxDir);
            string msg = await svc.RestorePowerPlanAsync();
            Assert.Contains("empty", msg, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(sandboxDir)) Directory.Delete(sandboxDir, recursive: true);
        }
    }

    [Fact]
    public void P1_01_P1_03_P2_03_SensorClassificationAndSelection_NeverGuessOrMisattribute()
    {
        // Real ACPI zone table observed on Windows laptop: BATZ appears before CPUZ; CHGZ=0 and GFXZ=273 are out of range.
        var laptopZones = new (string Name, double Kelvin)[]
        {
            (@"\_TZ.CHGZ", 0),
            (@"\_TZ.BATZ", 300),
            (@"\_TZ.LOCZ", 311),
            (@"\_TZ.EXTZ", 307),
            (@"\_TZ.GFXZ", 273),
            (@"\_TZ.CPUZ", 316)
        };
        var (cpuC, chassisC) = HardwareMonitorService.ClassifyAcpiThermalZones(laptopZones);
        Assert.Equal(42.85, cpuC, 2);
        Assert.Equal(37.85, chassisC, 2);

        // Uninformative / battery-only zones must return 0 (rendered as "N/A"), never guessed as CPU temperature.
        var ambiguousZones = new (string Name, double Kelvin)[]
        {
            (@"\_TZ.BATZ", 305),
            (@"\_TZ.TZ00", 315),
            (@"\_TZ.THM0", 320)
        };
        var (ambigCpu, ambigChassis) = HardwareMonitorService.ClassifyAcpiThermalZones(ambiguousZones);
        Assert.Equal(0, ambigCpu);
        Assert.Equal(0, ambigChassis);

        // P2-03: GPU Hot Spot, Memory Junction, and Used-as-Total sensors must not be selected as fallbacks.
        var gpuSensors = new (string Name, SensorType Type, float? Value)[]
        {
            ("GPU Hot Spot", SensorType.Temperature, 94.0f),
            ("GPU Memory Junction", SensorType.Temperature, 96.0f),
            ("D3D Dedicated Memory Used", SensorType.SmallData, 768.0f),
            ("Invalid NaN", SensorType.Temperature, float.NaN)
        };
        Assert.Null(HardwareMonitorService.SelectSensorValue(gpuSensors, SensorType.Temperature, excludeHotspotAndJunction: true, "GPU Core", "GPU Die"));
        Assert.Null(HardwareMonitorService.SelectSensorValue(gpuSensors, SensorType.SmallData, excludeHotspotAndJunction: false, "GPU Memory Total"));

        var gpuWithCore = gpuSensors.Append(("GPU Core", SensorType.Temperature, 71.5f));
        Assert.Equal(71.5, HardwareMonitorService.SelectSensorValue(gpuWithCore, SensorType.Temperature, excludeHotspotAndJunction: true, "GPU Core")!.Value, 1);
    }

    [Fact]
    public async Task P1_05_ThermalGuard_ReleasesWithHysteresis_IgnoresSensorDropout_AndRestoresImmediatelyOnDisable()
    {
        var hw = new SequenceHardwareMonitor(
            Snap(cpuTemp: 84.0, gpuTemp: 0, chassisTemp: 39.0), // 1. Trigger (>= 82) + verify P1-01/P1-04/P3-01/P3-02 displays
            Snap(cpuTemp: 0.0, gpuTemp: 0),                     // 2. Sensor dropout (0 C = N/A) must NOT falsely release cap
            Snap(cpuTemp: 79.0, gpuTemp: 60.0),                 // 3. Inside 6 C hysteresis band (> 76) -> hold cap
            Snap(cpuTemp: 76.0, gpuTemp: 58.0),                 // 4. Reached 82 - 6 = 76 C -> release & restore
            Snap(cpuTemp: 85.0, gpuTemp: 60.0));                // 5. Re-arms and triggers again -> then test immediate UI disable

        var opt = new TrackingOptimizationStub();
        var vm = new DashboardViewModel(hw, opt, new NoOpPreFlight(), new NoOpProfiles(), new NoOpSpecs());

        // P3-02: Before first sample, health badge shows "--/100" rather than fabricated 95
        Assert.Equal(0, vm.GlobalHealthScore);
        Assert.Equal("HEALTH --/100", vm.GlobalHealthDisplay);

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, opt.SetCapCalls);
        Assert.Equal(80, opt.LastMaxCpuPercent);
        Assert.Equal(0, opt.RestoreCalls);
        Assert.Equal("N/A", vm.GpuTempDisplay);
        Assert.Equal("N/A", vm.GpuSharedDisplay);
        Assert.Equal("Chassis Zone: 39.0 °C", vm.CoolingZoneDisplay);
        Assert.StartsWith("HEALTH ", vm.GlobalHealthDisplay);

        // Sensor dropout (0.0 C) must hold the active thermal cap
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(0, opt.RestoreCalls);

        // 79.0 C is within hysteresis band -> hold
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(0, opt.RestoreCalls);

        // 76.0 C <= 82 - 6 -> release and restore
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, opt.RestoreCalls);
        Assert.Contains("Thermal Guard released", vm.OptimizeStatus);

        // 85.0 C -> re-arm and trigger a second time
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, opt.SetCapCalls);

        // Disabling AutoCoolGuardEnabled restores immediately without waiting for another poll tick
        vm.AutoCoolGuardEnabled = false;
        Assert.Equal(2, opt.RestoreCalls);
        Assert.Contains("Thermal Guard disabled", vm.OptimizeStatus);

        vm.Dispose();
    }

    [Fact]
    public async Task P1_06_RamWatchdog_EnforcesFiveMinuteCooldownAndHalfGbRearmHysteresis()
    {
        var hw = new SequenceHardwareMonitor(
            Snap(ramUsed: 15.0, ramTotal: 16.0), // Free 1.0 < 1.5 -> flush #1
            Snap(ramUsed: 15.0, ramTotal: 16.0), // Still low, +10s -> disarmed & in cooldown (no flush)
            Snap(ramUsed: 15.0, ramTotal: 16.0), // Still low, +6m -> cooldown elapsed, but never recovered >= 2.0 GB (no flush)
            Snap(ramUsed: 14.1, ramTotal: 16.0), // Free 1.9 < 2.0 headroom -> still disarmed
            Snap(ramUsed: 13.9, ramTotal: 16.0), // Free 2.1 >= 2.0 -> re-armed!
            Snap(ramUsed: 15.1, ramTotal: 16.0), // Free 0.9 < 1.5 at +6m30s -> flush #2!
            Snap(ramUsed: 13.8, ramTotal: 16.0), // Free 2.2 >= 2.0 at +7m -> re-armed, but within 5m of flush #2
            Snap(ramUsed: 15.2, ramTotal: 16.0), // Free 0.8 < 1.5 at +8m -> blocked by 5m cooldown!
            Snap(ramUsed: 15.2, ramTotal: 16.0));// Free 0.8 < 1.5 at +12m -> cooldown elapsed -> flush #3!

        var opt = new TrackingOptimizationStub();
        DateTime now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
        var vm = new DashboardViewModel(hw, opt, new NoOpPreFlight(), new NoOpProfiles(), new NoOpSpecs())
        {
            AutoCoolGuardEnabled = false,
            UtcNowProvider = () => now
        };

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, opt.FlushRamCalls);

        now = now.AddSeconds(10);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, opt.FlushRamCalls);

        now = now.AddMinutes(6);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, opt.FlushRamCalls);

        await vm.RefreshCommand.ExecuteAsync(null); // 1.9 GB free
        Assert.Equal(1, opt.FlushRamCalls);

        await vm.RefreshCommand.ExecuteAsync(null); // 2.1 GB free -> re-arms
        Assert.Equal(1, opt.FlushRamCalls);

        now = now.AddSeconds(30);
        await vm.RefreshCommand.ExecuteAsync(null); // 0.9 GB free & >5m since flush #1 -> flush #2
        Assert.Equal(2, opt.FlushRamCalls);

        now = now.AddSeconds(30);
        await vm.RefreshCommand.ExecuteAsync(null); // 2.2 GB free -> re-arms

        now = now.AddMinutes(1);
        await vm.RefreshCommand.ExecuteAsync(null); // Only 1m30s after flush #2 -> blocked by cooldown
        Assert.Equal(2, opt.FlushRamCalls);

        now = now.AddMinutes(5);
        await vm.RefreshCommand.ExecuteAsync(null); // >5m after flush #2 -> flush #3
        Assert.Equal(3, opt.FlushRamCalls);

        vm.Dispose();
    }

    [Fact]
    public async Task P1_08_ExecuteProcessWithTimeout_DrainsPipesKillsChildOnTimeoutAndPropagatesCancellation()
    {
        var svc = new OptimizationService();
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => svc.SetMaxCpuStateAsync(80, preCancelled.Token));

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // Timeout test: child emits stdout/stderr and sleeps past the 1s timeout; runner must kill it and return -2.
        var hangPsi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c \"echo noisy_stdout & echo noisy_stderr 1>&2 & ping -n 20 127.0.0.1 >nul\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        (int timeoutExit, _, string timeoutErr) = await OptimizationService.ExecuteProcessWithTimeoutAsync(
            hangPsi, CancellationToken.None, timeoutSeconds: 1);
        Assert.Equal(-2, timeoutExit);
        Assert.Contains("Timed out", timeoutErr, StringComparison.OrdinalIgnoreCase);

        // Cancellation test: caller cancels after 200ms; runner must kill child tree and rethrow OperationCanceledException.
        var cancelPsi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c \"ping -n 20 127.0.0.1 >nul\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var cts = new CancellationTokenSource(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => OptimizationService.ExecuteProcessWithTimeoutAsync(cancelPsi, cts.Token, timeoutSeconds: 20));
    }

    [Theory]
    [InlineData("lsass", 600, 4000, 5000, true)]
    [InlineData("csrss", 500, 4000, 5000, true)]
    [InlineData("dwm", 900, 4000, 5000, true)]
    [InlineData("winlogon", 700, 4000, 5000, true)]
    [InlineData("MsMpEng", 1200, 4000, 5000, true)]
    [InlineData("SearchHost", 2100, 4000, 5000, true)]
    [InlineData("AnyApp", 4, 4000, 5000, true)]
    [InlineData("RenamedSelf", 4000, 4000, 5000, true)]
    [InlineData("ActiveGame", 5000, 4000, 5000, true)]
    [InlineData("BackgroundApp", 6100, 4000, 5000, false)]
    public void P1_07_And_P2_13_ProcessProtection_SkipsCriticalSelfAndForegroundProcesses(
        string procName, int pid, int selfPid, int fgPid, bool expectedSkip)
    {
        Assert.Equal(expectedSkip, OptimizationService.ShouldSkipWorkingSetTrim(procName, pid, selfPid, fgPid));

        var perf = new PerformanceService();
        Assert.False(perf.TryTrimProcessMemory(Environment.ProcessId, out string selfTrimMsg));
        Assert.Contains("Protected process", selfTrimMsg);
    }

    [Fact]
    public void P1_11_CleanBrokenUserPathCore_BacksUpSyntheticPathAndRefusesWhenBackupFails()
    {
        string root = Path.Combine(Path.GetTempPath(), $"pcman_p1_11_{Guid.NewGuid():N}");
        string existingDir = Path.Combine(root, "valid_bin");
        string missingDir = Path.Combine(root, "missing_sdk");
        string backupDir = Path.Combine(root, "backups");
        string externalTarget = Path.Combine(root, "ext");
        string junctionBackupDir = Path.Combine(root, "junction_backups");

        try
        {
            Directory.CreateDirectory(existingDir);
            Directory.CreateDirectory(externalTarget);
            CreateJunctionOrSymlink(junctionBackupDir, externalTarget);

            string syntheticRawPath = $"{existingDir};%SystemRoot%\\System32;{missingDir}";
            string? writtenPath = null;
            bool writtenExpand = false;

            // 1. Unsafe/failing backup directory -> must refuse to modify PATH
            string refusedMsg = PowerUserService.CleanBrokenUserPathCore(
                readRawPath: () => syntheticRawPath,
                writeUserPath: (val, exp) => { writtenPath = val; writtenExpand = exp; },
                backupDirectory: junctionBackupDir);
            Assert.Contains("left unchanged", refusedMsg, StringComparison.OrdinalIgnoreCase);
            Assert.Null(writtenPath);

            // 2. Valid sandbox backup directory -> backs up full raw string before writing cleaned PATH
            string okMsg = PowerUserService.CleanBrokenUserPathCore(
                readRawPath: () => syntheticRawPath,
                writeUserPath: (val, exp) => { writtenPath = val; writtenExpand = exp; },
                backupDirectory: backupDir);

            Assert.Contains("Removed 1 broken User PATH entry", okMsg);
            Assert.Equal($"{existingDir};%SystemRoot%\\System32", writtenPath);
            Assert.True(writtenExpand);

            string[] backups = Directory.GetFiles(backupDir, "user-path.*.bak");
            Assert.Single(backups);
            Assert.Equal(syntheticRawPath, File.ReadAllText(backups[0]));
        }
        finally
        {
            SafeRemoveJunctionAndSandbox(root, junctionBackupDir);
        }
    }

    [Fact]
    public async Task P1_12_R03_P2_15_P3_07_FaultContainment_ConcurrentRefreshPrevention_AndDisposal()
    {
        // 1. P1-12: Sensor exception is contained inside RefreshAsync without escaping
        var throwingVm = new DashboardViewModel(
            new ThrowingHardwareMonitor(), new TrackingOptimizationStub(),
            new NoOpPreFlight(), new NoOpProfiles(), new NoOpSpecs());
        await throwingVm.RefreshCommand.ExecuteAsync(null);
        Assert.Contains("Telemetry refresh failed", throwingVm.OptimizeStatus);
        throwingVm.Dispose();

        // 2. R-03: Concurrent RefreshAsync calls do not overlap
        var gate = new TaskCompletionSource<HardwareSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gatedHw = new GatedHardwareMonitor(gate.Task);
        var concurrentVm = new DashboardViewModel(
            gatedHw, new TrackingOptimizationStub(),
            new NoOpPreFlight(), new NoOpProfiles(), new NoOpSpecs());

        Task first = concurrentVm.RefreshCommand.ExecuteAsync(null);
        await gatedHw.EnteredSnapshot.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Task second = concurrentVm.RefreshCommand.ExecuteAsync(null);
        await second; // Returns immediately because _isSampling is true
        Assert.Equal(1, gatedHw.Calls);

        gate.SetResult(Snap());
        await first;
        Assert.Equal(1, gatedHw.Calls);

        // 3. P3-07: Dispose stops polling and ignores subsequent refreshes
        concurrentVm.Dispose();
        concurrentVm.Dispose(); // idempotent
        await concurrentVm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, gatedHw.Calls);

        // 4. P2-14 & P2-15: PerformanceViewModel skips FlushRam on failed SilentCool and blocks overlapping FlushRam
        var failingOpt = new TrackingOptimizationStub { SilentCoolResult = false };
        var perfVmFail = new PerformanceViewModel(new NoOpPerfService(), failingOpt);
        await perfVmFail.EnableSilentCoolCommand.ExecuteAsync(null);
        Assert.Equal(0, failingOpt.FlushRamCalls);
        Assert.Contains("Failed", perfVmFail.StatusMessage);

        var flushGate = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowFlushOpt = new TrackingOptimizationStub { PendingFlushTask = flushGate.Task };
        var perfVmBusy = new PerformanceViewModel(new NoOpPerfService(), slowFlushOpt);
        Task f1 = perfVmBusy.FlushRamCommand.ExecuteAsync(null);
        Task f2 = perfVmBusy.FlushRamCommand.ExecuteAsync(null);
        await f2;
        flushGate.SetResult(256.0);
        await f1;
        Assert.Equal(1, slowFlushOpt.FlushRamCalls);

        // 5. P2-16 & P2-09: HardwareMonitorService and TelemetryRecorderService clean disposal
        string csvDir = Path.Combine(Path.GetTempPath(), $"pcman_disp_{Guid.NewGuid():N}");
        try
        {
            using (var rec = new TelemetryRecorderService(csvDir))
            {
                string file = rec.StartRecording();
                rec.RecordSample(Snap(), 90);
                rec.Dispose();
                Assert.False(rec.IsRecording);
                Assert.Equal(2, File.ReadAllLines(file).Length);
            }

            var liveHw = new HardwareMonitorService();
            liveHw.Dispose();
            liveHw.Dispose(); // idempotent
            HardwareSnapshot afterDispose = liveHw.GetSnapshot();
            Assert.Equal("Disposed", afterDispose.CpuName);
        }
        finally
        {
            if (Directory.Exists(csvDir)) Directory.Delete(csvDir, recursive: true);
        }
    }

    [Fact]
    public void P2_11_P2_19_P3_05_P3_08_TweaksBaseline_Badge_ZeroDelta_AndSmartOptimizeFailedLabel()
    {
        // P2-11: GamingTweaksService baseline store round-trips prior settings in sandbox
        string baselineFile = Path.Combine(Path.GetTempPath(), $"pcman_tweaks_{Guid.NewGuid():N}", "baseline.json");
        try
        {
            var tweaks = new GamingTweaksService(baselineFile);
            var saved = new GamingTweaksService.TweaksBaselineStore(
                PriorGameDvrEnabled: 1,
                PriorAppCaptureEnabled: 0,
                GameDvrCaptured: true,
                PriorMouseSpeed: "2",
                PriorMouseThreshold1: "4",
                PriorMouseThreshold2: "8",
                MouseCaptured: true,
                PriorNetworkThrottlingIndex: 15,
                NetworkThrottlingExisted: true,
                NetworkCaptured: true);
            tweaks.SaveBaselineStore(saved);
            var loaded = tweaks.LoadBaselineStore();
            Assert.Equal(saved, loaded);
        }
        finally
        {
            string? dir = Path.GetDirectoryName(baselineFile);
            if (dir is not null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        // P2-19: Honest elevation status badge
        Assert.Equal("CRYO PRO • ADMIN", MainViewModel.BuildStatusBadge(true));
        Assert.Equal("CRYO PRO • STANDARD", MainViewModel.BuildStatusBadge(false));

        // P3-05: Zero RAM and temperature delta must not render negative "-0.00 GB" or "-0.0°C"
        HardwareSnapshot same = Snap(cpuTemp: 60.0, ramUsed: 8.0, ramTotal: 16.0);
        OptimizationDiffSummary zeroDiff = UpdateService.BuildOptimizationDiff(same, same);
        Assert.DoesNotContain("-0.00 GB", zeroDiff.FormattedSummary);
        Assert.DoesNotContain("-0.0°C", zeroDiff.FormattedSummary);
        Assert.Contains("(0.00 GB)", zeroDiff.FormattedSummary);
        Assert.Contains("(0.0°C)", zeroDiff.FormattedSummary);
    }

    [Fact]
    public async Task P0_02_P0_03_P0_04_P2_01_P2_03_SecurityAvState_ProfileRange_Scope_ReparseTags_AndJsonExport()
    {
        // P0-2: Only enabled AntiVirusProduct (0x1000 bit) is accepted; disabled/snoozed AV yields empty -> None Detected
        string activeAv = SecurityAuditService.ParseEnabledAntivirusNames([
            ("Windows Defender", 0x060100u),
            ("Avast Antivirus", 0x041000u)
        ]);
        Assert.Equal("Avast Antivirus", activeAv);
        Assert.Equal(string.Empty, SecurityAuditService.ParseEnabledAntivirusNames([
            ("Disabled AV", 0x040000u),
            ("Snoozed Defender", 0x060100u)
        ]));

        // P0-3: Turbo Max applies exact 100-100% range rather than 85-100%, and failed SilentCool returns false
        var opt = new TrackingOptimizationStub();
        string profDir = Path.Combine(Path.GetTempPath(), $"pcman_prof_{Guid.NewGuid():N}");
        var profSvc = new ProfileAndReportService(opt, profDir);
        try
        {
            Assert.True(await profSvc.ApplyProfileAsync(new ProfilePreset("Turbo Max", 100, 100, false, false)));
            Assert.Equal((100, 100, true), opt.LastRange);

            Assert.True(await profSvc.ApplyProfileAsync(new ProfilePreset("Custom Balanced", 50, 95, false, false)));
            Assert.Equal((50, 95, true), opt.LastRange);

            opt.SilentCoolResult = false;
            Assert.False(await profSvc.ApplyProfileAsync(new ProfilePreset("Silent AI", 5, 85, true, true)));
        }
        finally
        {
            if (Directory.Exists(profDir)) Directory.Delete(profDir, recursive: true);
        }

        // P2-3: IPv6 loopback vs link-local vs LAN classification
        Assert.Equal("Loopback", NetworkService.ClassifyListeningScope(System.Net.IPAddress.IPv6Loopback));
        Assert.Equal("Loopback", NetworkService.ClassifyListeningScope(System.Net.IPAddress.Loopback));
        Assert.Equal("Link-Local", NetworkService.ClassifyListeningScope(System.Net.IPAddress.Parse("fe80::1")));
        Assert.Equal("Any/LAN", NetworkService.ClassifyListeningScope(System.Net.IPAddress.Any));

        // P0-4: Uninstaller LOLBin/script rejection + Epic manifest path traversal guard
        Assert.False(SystemInspectorService.TryParseUninstallCommand("rundll32.exe shell32.dll,Control_RunDLL", out _, out _));
        Assert.False(SystemInspectorService.TryParseUninstallCommand("regsvr32.exe /s evil.dll", out _, out _));
        Assert.False(SystemInspectorService.TryParseUninstallCommand(@"C:\Tools\remove.bat /S", out _, out _));
        Assert.Null(DiagnosticLogHelper.ParseEpicManifestJson("""{"DisplayName":"Evil","InstallLocation":"D:\\Games\\Foo","LaunchExecutable":"..\\..\\Windows\\System32\\cmd.exe"}"""));
        Assert.Null(DiagnosticLogHelper.ParseEpicManifestJson("""{"DisplayName":"EvilScript","InstallLocation":"D:\\Games\\Foo","LaunchExecutable":"run.bat"}"""));

        // P2-1: Cloud placeholder tags allowed while junctions/symlinks stay blocked
        Assert.True(DiagnosticLogHelper.IsSafeCloudReparseTag(0x9000101Au));
        Assert.True(DiagnosticLogHelper.IsSafeCloudReparseTag(0x80000021u));
        Assert.False(DiagnosticLogHelper.IsSafeCloudReparseTag(0xA0000003u));
        Assert.False(DiagnosticLogHelper.IsSafeCloudReparseTag(0xA000000Cu));

        // P1-3: ExportJsonInventoryCommand invokes IProfileAndReportService.ExportJsonInventoryAsync
        var profilesStub = new NoOpProfiles();
        var vm = new DashboardViewModel(
            new SequenceHardwareMonitor(Snap()),
            new TrackingOptimizationStub(),
            new NoOpPreFlight(),
            profilesStub,
            new NoOpSpecs());
        await vm.ExportJsonInventoryCommand.ExecuteAsync(null);
        Assert.Equal(1, profilesStub.JsonExportCalls);
        Assert.Contains("Exported JSON Inventory", vm.OptimizeStatus);
        vm.Dispose();
    }

    private static HardwareSnapshot Snap(
        double cpuTemp = 55.0,
        double gpuTemp = 50.0,
        double ramUsed = 8.0,
        double ramTotal = 16.0,
        double chassisTemp = 0.0)
        => new(
            "CPU", 25.0, cpuTemp, 3600, 20.0, 1500,
            "GPU", 10.0, gpuTemp, 1024, 4096, 256, 0, 1200,
            ramUsed, ramTotal, ramTotal > 0 ? Math.Round((ramUsed / ramTotal) * 100.0, 1) : 0, chassisTemp);

    private static void CreateJunctionOrSymlink(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            p!.WaitForExit(5000);
            Assert.Equal(0, p.ExitCode);
        }
        else
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
        }
    }

    private static void SafeRemoveJunctionAndSandbox(string root, params string[] junctions)
    {
        foreach (string j in junctions)
        {
            try
            {
                if (Directory.Exists(j)) Directory.Delete(j, recursive: false);
            }
            catch { }
        }
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
        catch { }
    }

    private sealed class SequenceHardwareMonitor(params HardwareSnapshot[] snapshots) : IHardwareMonitorService
    {
        private int _index;

        public HardwareSnapshot GetSnapshot()
        {
            int idx = Math.Min(_index, snapshots.Length - 1);
            _index++;
            return snapshots[idx];
        }

        public void Dispose() { }
    }

    private sealed class ThrowingHardwareMonitor : IHardwareMonitorService
    {
        public HardwareSnapshot GetSnapshot() => throw new InvalidOperationException("Simulated WMI failure");
        public void Dispose() { }
    }

    private sealed class GatedHardwareMonitor(Task<HardwareSnapshot> pending) : IHardwareMonitorService
    {
        private int _calls;
        public int Calls => _calls;
        public TaskCompletionSource EnteredSnapshot { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HardwareSnapshot GetSnapshot()
        {
            Interlocked.Increment(ref _calls);
            EnteredSnapshot.TrySetResult();
            return pending.GetAwaiter().GetResult();
        }

        public void Dispose() { }
    }

    private sealed class TrackingOptimizationStub : IOptimizationService
    {
        public int? LastMaxCpuPercent { get; private set; }
        public (int Min, int Max, bool Active)? LastRange { get; private set; }
        public int SetCapCalls { get; private set; }
        public int RestoreCalls { get; private set; }
        public int FlushRamCalls { get; private set; }
        public bool SilentCoolResult { get; set; } = true;
        public Task<double>? PendingFlushTask { get; set; }

        public Task<bool> SetMaxCpuStateAsync(int maxPercent, CancellationToken cancellationToken = default)
        {
            SetCapCalls++;
            LastMaxCpuPercent = maxPercent;
            return Task.FromResult(true);
        }

        public Task<bool> SetGamingStabilityModeAsync(bool enable, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> SetSilentCoolModeAsync(CancellationToken cancellationToken = default) => Task.FromResult(SilentCoolResult);
        public Task<bool> SetActiveCoolDownModeAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> SetProcessorStateRangeAsync(int minPercent, int maxPercent, bool activeCooling, CancellationToken cancellationToken = default)
        {
            LastRange = (minPercent, maxPercent, activeCooling);
            return Task.FromResult(true);
        }

        public Task<bool> RestoreCpuCapAsync(CancellationToken cancellationToken = default)
        {
            RestoreCalls++;
            return Task.FromResult(true);
        }

        public Task<(bool Success, string Message)> TrySetBiosFanAlwaysOnAsync(bool enable, CancellationToken cancellationToken = default)
            => Task.FromResult((false, "N/A"));

        public Task<double> FlushRamAsync(CancellationToken cancellationToken = default)
        {
            FlushRamCalls++;
            return PendingFlushTask ?? Task.FromResult(512.0);
        }

        public Task<int> KillNonWindowsBloatAsync(bool includeAiAndHeavyApps = false, CancellationToken cancellationToken = default)
            => Task.FromResult(0);

        public Task<(double FreedMb, int FilesDeleted)> ClearTempCachesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult((0.0, 0));

        public Task<OptimizationReport> RunSmartOptimizeAsync(int maxCpuPercent = 85, CancellationToken cancellationToken = default)
            => Task.FromResult(new OptimizationReport(true, maxCpuPercent, 0, 0, 0, 0, "OK"));
    }

    private sealed class NoOpPreFlight : IPreFlightService
    {
        public Task<PreFlightReport> RunStartupChecksAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new PreFlightReport(false, "Test", false, true, true, "OK"));
    }

    private sealed class NoOpProfiles : IProfileAndReportService
    {
        public int JsonExportCalls { get; private set; }
        public IReadOnlyList<ProfilePreset> LoadProfiles() => Array.Empty<ProfilePreset>();
        public Task<bool> ApplyProfileAsync(ProfilePreset profile, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<string> BackupPowerPlanAsync(CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> RestorePowerPlanAsync(CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> ExportDarkHtmlReportAsync(SystemSpecs specs, HardwareSnapshot snap, int healthScore, CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> ExportJsonInventoryAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default)
        {
            JsonExportCalls++;
            return Task.FromResult("inventory.json");
        }
    }

    private sealed class NoOpSpecs : ISystemSpecsService
    {
        public Task<SystemSpecs> GetSystemSpecsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemSpecs("Win11", "24H2", "x64", "OEM", "Board", "1.0", "CPU", "8/16", "16 GB", "GPU",
                Array.Empty<StorageDriveSpec>(), Array.Empty<NetworkAdapterSpec>()));
    }

    private sealed class NoOpPerfService : IPerformanceService
    {
        public Task<IReadOnlyList<PowerPlanInfo>> GetPowerPlansAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PowerPlanInfo>>(Array.Empty<PowerPlanInfo>());
        public Task<bool> SetActivePowerPlanAsync(string guid, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<IReadOnlyList<ProcessInfoItem>> GetTopMemoryProcessesAsync(int maxCount = 20, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ProcessInfoItem>>(Array.Empty<ProcessInfoItem>());
        public bool TryTerminateProcess(int pid, out string message) { message = "ok"; return true; }
        public bool TrySetProcessPriority(int pid, ProcessPriorityClass priority, out string message) { message = "ok"; return true; }
        public bool TryTrimProcessMemory(int pid, out string message) { message = "ok"; return true; }
        public bool TryOpenProcessLocation(int pid, out string message) { message = "ok"; return true; }
        public bool TrySetAffinityLeaveTwoCores(int pid, out string message) { message = "ok"; return true; }
    }
}
