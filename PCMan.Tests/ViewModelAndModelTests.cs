using PCMan.Interfaces;
using PCMan.Models;
using PCMan.ViewModels;
using Xunit;

namespace PCMan.Tests;

public sealed class ViewModelAndModelTests
{
    [Fact]
    public async Task DashboardViewModel_RefreshUpdatesMetricsScoreAndThermalGuard()
    {
        var hw = new StubHardwareMonitor(new HardwareSnapshot(
            "Test CPU", 45.0, 84.0, 3900, 40.0, 2600,
            "Test GPU", 30.0, 72.0, 2048, 8192, 512, 16.0, 1500,
            15.0, 16.0, 93.8, 50.0));
        var opt = new StubOptimizationService();
        var preFlight = new StubPreFlightService();
        var profiles = new StubProfileService();
        var specs = new StubSpecsService();

        var vm = new DashboardViewModel(hw, opt, preFlight, profiles, specs);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Test CPU", vm.CpuName);
        Assert.Equal("84.0 °C", vm.CpuTempDisplay);
        Assert.Equal("HOT", vm.ThermalBadge);
        // Temp 84 -> penalty (int)((84-70)*1.5)=21; RAM 93.8 -> penalty (int)((93.8-80)*1.5)=20; 100-21-20 = 59
        Assert.Equal(59, vm.GlobalHealthScore);
        Assert.Equal(80, opt.LastMaxCpuPercent);
        Assert.Equal(1, opt.FlushRamCalls); // Auto-RAM watchdog triggered because 16.0 - 15.0 < 1.5 GB
    }

    [Fact]
    public async Task DiagnosticsViewModel_RunBenchmarkAndLoadEvents_UpdatesObservableState()
    {
        var vm = new DiagnosticsViewModel(
            new StubDiagnosticsService(),
            new StubBenchmarkService(),
            new StubSpecsService(),
            new StubHardwareMonitor(new HardwareSnapshot("CPU", 10, 50, 3000, 15, 0, "GPU", 5, 40, 0, 0, 0, 0, 0, 4, 16, 25, 0)));

        await vm.LoadEventsCommand.ExecuteAsync(null);
        Assert.Single(vm.RecentErrors);
        Assert.Contains("1 recent System error", vm.StatusMessage);

        await vm.RunBenchmarkCommand.ExecuteAsync(null);
        Assert.Contains("Score: 2500", vm.BenchmarkSummary);
        Assert.Contains("Avg: 4.2ms", vm.BenchmarkSummary);
    }

    [Fact]
    public async Task AiStudioViewModel_RefreshAndCleanPrivacy_UpdatesStatusAndLogs()
    {
        var vm = new AiStudioViewModel(
            new StubDiagnosticsService(),
            new StubHardwareMonitor(new HardwareSnapshot("CPU", 10, 50, 3000, 15, 0, "GPU", 5, 40, 0, 0, 0, 0, 0, 4, 16, 25, 0)),
            new StubSpecsService(),
            new StubPrivacyService());

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Single(vm.ScannedLogs);
        Assert.Contains("88%", vm.PrivacyStatus);

        await vm.CleanPrivacyTracesCommand.ExecuteAsync(null);
        Assert.Contains("Cleaned 3 recent", vm.PrivacyStatus);
    }

    private sealed class StubHardwareMonitor(HardwareSnapshot snap) : IHardwareMonitorService
    {
        public HardwareSnapshot GetSnapshot() => snap;
        public void Dispose() { }
    }

    private sealed class StubOptimizationService : IOptimizationService
    {
        public int? LastMaxCpuPercent { get; private set; }
        public int FlushRamCalls { get; private set; }

        public Task<bool> SetMaxCpuStateAsync(int maxPercent, CancellationToken cancellationToken = default)
        {
            LastMaxCpuPercent = maxPercent;
            return Task.FromResult(true);
        }

        public Task<bool> SetGamingStabilityModeAsync(bool enable, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> SetSilentCoolModeAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> SetActiveCoolDownModeAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<(bool Success, string Message)> TrySetBiosFanAlwaysOnAsync(bool enable, CancellationToken cancellationToken = default) => Task.FromResult((false, "N/A"));

        public Task<double> FlushRamAsync(CancellationToken cancellationToken = default)
        {
            FlushRamCalls++;
            return Task.FromResult(512.0);
        }

        public Task<int> KillNonWindowsBloatAsync(bool includeAiAndHeavyApps = false, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<(double FreedMb, int FilesDeleted)> ClearTempCachesAsync(CancellationToken cancellationToken = default) => Task.FromResult((0.0, 0));
        public Task<OptimizationReport> RunSmartOptimizeAsync(int maxCpuPercent = 85, CancellationToken cancellationToken = default)
            => Task.FromResult(new OptimizationReport(true, maxCpuPercent, 0, 0, 0, 0, "OK"));
    }

    private sealed class StubPreFlightService : IPreFlightService
    {
        public Task<PreFlightReport> RunStartupChecksAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new PreFlightReport(false, "CI Runner", false, true, true, "CI Ready"));
    }

    private sealed class StubProfileService : IProfileAndReportService
    {
        public IReadOnlyList<ProfilePreset> LoadProfiles() => [new("Silent AI", 5, 85, true, true)];
        public Task<bool> ApplyProfileAsync(ProfilePreset profile, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<string> BackupPowerPlanAsync(CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> RestorePowerPlanAsync(CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> ExportDarkHtmlReportAsync(SystemSpecs specs, HardwareSnapshot snap, int healthScore, CancellationToken cancellationToken = default) => Task.FromResult("ok");
        public Task<string> ExportJsonInventoryAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default) => Task.FromResult("ok");
    }

    private sealed class StubSpecsService : ISystemSpecsService
    {
        public Task<SystemSpecs> GetSystemSpecsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemSpecs("Win11", "23H2", "x64", "OEM", "Board", "1.0", "CPU", "8/16", "16 GB", "GPU", Array.Empty<StorageDriveSpec>(), Array.Empty<NetworkAdapterSpec>()));
    }

    private sealed class StubDiagnosticsService : IDiagnosticsService
    {
        public void LaunchElevatedCommand(string command) { }
        public Task<IReadOnlyList<SystemEventItem>> GetRecentSystemErrorsAsync(int maxCount = 10, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SystemEventItem>>([new SystemEventItem(DateTime.UtcNow, "Kernel-Power", "Simulated error")]);
        public Task<string> ExportHealthReportAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default) => Task.FromResult("report.txt");
    }

    private sealed class StubBenchmarkService : IBenchmarkService
    {
        public Task<BenchmarkResult> RunBenchmarkAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new BenchmarkResult(4.2, 6.8, 12.1, 24000, 50.0, 54.5, 2500));
    }

    private sealed class StubPrivacyService : IPrivacyService
    {
        public int GetPrivacyCleanScore() => 88;
        public Task<PrivacyCleanReport> CleanAllTracesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new PrivacyCleanReport(3, 2, 1, false, 12.4));
    }
}
