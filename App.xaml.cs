using System.Windows;
using PCMan.Interfaces;
using PCMan.Services;
using PCMan.ViewModels;

namespace PCMan;

/// <summary>
/// Application entry point and lightweight service registry.
/// </summary>
public partial class App : Application
{
    public static IHardwareMonitorService HardwareMonitor { get; } = new HardwareMonitorService();
    public static ISystemSpecsService SystemSpecs { get; } = new SystemSpecsService();
    public static IGameLibraryService GameLibrary { get; } = new GameLibraryService();
    public static IPerformanceService Performance { get; } = new PerformanceService();
    public static IOptimizationService Optimization { get; } = new OptimizationService();
    public static IPreFlightService PreFlight { get; } = new PreFlightService(HardwareMonitor);
    public static INetworkService Network { get; } = new NetworkService();
    public static IStorageService Storage { get; } = new StorageService();
    public static IBatteryService Battery { get; } = new BatteryService();
    public static IStartupService StartupManager { get; } = new StartupService();
    public static IPrivacyService Privacy { get; } = new PrivacyService();
    public static IDiagnosticsService Diagnostics { get; } = new DiagnosticsService();
    public static IBenchmarkService Benchmark { get; } = new BenchmarkService(HardwareMonitor);
    public static IProToolsService ProTools { get; } = new ProToolsService();
    public static IProfileAndReportService ProfilesAndReports { get; } = new ProfileAndReportService(Optimization);

    public static DashboardViewModel DashboardVm { get; } = new(HardwareMonitor, Optimization, PreFlight, ProfilesAndReports, SystemSpecs);
    public static GamesViewModel GamesVm { get; } = new(GameLibrary, Performance);
    public static PerformanceViewModel PerformanceVm { get; } = new(Performance, Optimization);
    public static NetworkViewModel NetworkVm { get; } = new(Network);
    public static SystemHubViewModel SystemHubVm { get; } = new(Storage, Battery, StartupManager, Optimization);
    public static AiStudioViewModel AiStudioVm { get; } = new(Diagnostics, HardwareMonitor, SystemSpecs, Privacy);
    public static DiagnosticsViewModel DiagnosticsVm { get; } = new(Diagnostics, Benchmark, SystemSpecs, HardwareMonitor);
    public static ProToolsViewModel ProToolsVm { get; } = new(ProTools);
    public static ItSpecsViewModel ItSpecsVm { get; } = new(SystemSpecs);

    protected override void OnExit(ExitEventArgs e)
    {
        DashboardVm.StopPolling();
        HardwareMonitor.Dispose();
        base.OnExit(e);
    }
}
