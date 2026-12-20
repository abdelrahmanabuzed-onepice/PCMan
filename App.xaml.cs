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
    public static ISettingsService Settings { get; } = new SettingsService();
    public static IGameDetectorService GameDetector { get; } = new GameDetectorService();
    public static IActivityLogService ActivityLog { get; } = new ActivityLogService();
    public static IGamingTweaksService GamingTweaks { get; } = new GamingTweaksService();
    public static ISecurityAuditService SecurityAudit { get; } = new SecurityAuditService();
    public static IBrowserCacheService BrowserCache { get; } = new BrowserCacheService();
    public static ISystemInspectorService SystemInspector { get; } = new SystemInspectorService();
    public static IPowerUserService PowerUser { get; } = new PowerUserService();
    public static IUpdateService UpdateChecker { get; } = new UpdateService();
    public static ITelemetryRecorderService TelemetryRecorder { get; } = new TelemetryRecorderService();

    public static DashboardViewModel DashboardVm { get; } = new(HardwareMonitor, Optimization, PreFlight, ProfilesAndReports, SystemSpecs, Settings, GameDetector, ActivityLog, UpdateChecker, TelemetryRecorder);
    public static GamesViewModel GamesVm { get; } = new(GameLibrary, Performance);
    public static PerformanceViewModel PerformanceVm { get; } = new(Performance, Optimization);
    public static NetworkViewModel NetworkVm { get; } = new(Network);
    public static SystemHubViewModel SystemHubVm { get; } = new(Storage, Battery, StartupManager, Optimization, SystemInspector);
    public static AiStudioViewModel AiStudioVm { get; } = new(Diagnostics, HardwareMonitor, SystemSpecs, Privacy);
    public static DiagnosticsViewModel DiagnosticsVm { get; } = new(Diagnostics, Benchmark, SystemSpecs, HardwareMonitor);
    public static ProToolsViewModel ProToolsVm { get; } = new(ProTools, GamingTweaks, SecurityAudit, BrowserCache, PowerUser, Settings);
    public static ItSpecsViewModel ItSpecsVm { get; } = new(SystemSpecs);

    protected override void OnExit(ExitEventArgs e)
    {
        DashboardVm.Dispose();
        if (TelemetryRecorder.IsRecording)
        {
            TelemetryRecorder.StopRecording();
        }
        if (TelemetryRecorder is IDisposable disposableRecorder)
        {
            disposableRecorder.Dispose();
        }

        try
        {
            // A CPU cap applied by the thermal guard, Smart Optimize or a profile must not outlive this process,
            // and HardwareMonitor.Dispose() must not stall the WPF UI thread behind an in-flight WMI snapshot.
            Task.Run(async () =>
            {
                try
                {
                    await Optimization.RestoreCpuCapAsync();
                }
                finally
                {
                    HardwareMonitor.Dispose();
                }
            }).Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // Never block or crash shutdown on powercfg or WMI cleanup.
            try { HardwareMonitor.Dispose(); } catch { }
        }

        base.OnExit(e);
    }
}
