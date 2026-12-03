using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Live telemetry, startup pre-flight check, Global Health Score, Profiles, and Smart Optimize view model.
/// </summary>
public partial class DashboardViewModel : ObservableObject
{
    private const double AutoCoolThresholdCelsius = 82.0;

    private readonly IHardwareMonitorService _hardwareService;
    private readonly IOptimizationService _optimizationService;
    private readonly IPreFlightService _preFlightService;
    private readonly IProfileAndReportService _profileService;
    private readonly ISystemSpecsService _specsService;
    private readonly DispatcherTimer _timer;
    private bool _isSampling;
    private bool _autoCoolTriggered;
    private bool _preFlightRan;

    [ObservableProperty] private string _cpuName = "Detecting CPU...";
    [ObservableProperty] private double _cpuLoadPercent;
    [ObservableProperty] private string _cpuTempDisplay = "-- °C";
    [ObservableProperty] private string _cpuClockDisplay = "-- MHz";
    [ObservableProperty] private string _cpuPowerDisplay = "-- W";
    [ObservableProperty] private string _cpuFanDisplay = "-- RPM";

    [ObservableProperty] private string _gpuName = "Detecting GPU...";
    [ObservableProperty] private double _gpuLoadPercent;
    [ObservableProperty] private string _gpuTempDisplay = "-- °C";
    [ObservableProperty] private string _gpuVramDisplay = "-- / -- MB";
    [ObservableProperty] private string _gpuSharedDisplay = "-- / -- GB";
    [ObservableProperty] private string _gpuFanDisplay = "Auto (EC)";

    [ObservableProperty] private double _ramLoadPercent;
    [ObservableProperty] private string _ramUsageDisplay = "-- / -- GB";

    [ObservableProperty] private bool _autoCoolGuardEnabled = true;
    [ObservableProperty] private bool _autoRamWatchdogEnabled = true;
    [ObservableProperty] private double _autoCoolThresholdCelsiusSetting = 82.0;
    [ObservableProperty] private double _peakCpuTempCelsius;
    [ObservableProperty] private double _peakCpuClockMhz;
    [ObservableProperty] private bool _isOptimizing;
    [ObservableProperty] private string _machineProfileStatus = "Running startup hardware & privilege checks...";
    [ObservableProperty] private string _optimizeStatus = "Auto Thermal Guard active (82°C threshold).";
    [ObservableProperty] private string _uptimeDisplay = "Uptime: 00:00:00";
    [ObservableProperty] private string _thermalBadge = "COOL";
    [ObservableProperty] private int _globalHealthScore = 95;
    [ObservableProperty] private string _lastUpdated = "Waiting for telemetry...";

    public ObservableCollection<ProfilePreset> Profiles { get; } = new();

    public DashboardViewModel(
        IHardwareMonitorService hardwareService,
        IOptimizationService optimizationService,
        IPreFlightService preFlightService,
        IProfileAndReportService profileService,
        ISystemSpecsService specsService)
    {
        _hardwareService = hardwareService;
        _optimizationService = optimizationService;
        _preFlightService = preFlightService;
        _profileService = profileService;
        _specsService = specsService;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _timer.Tick += async (_, _) => await RefreshAsync();

        foreach (var p in _profileService.LoadProfiles())
        {
            Profiles.Add(p);
        }
    }

    [RelayCommand]
    private async Task ApplyProfileAsync(ProfilePreset? profile)
    {
        if (profile is null)
        {
            return;
        }

        bool ok = await _profileService.ApplyProfileAsync(profile);
        AutoRamWatchdogEnabled = profile.AutoRamWatchdog;
        OptimizeStatus = ok
            ? $"Applied Profile '{profile.Name}' (CPU {profile.MinCpuPercent}-{profile.MaxCpuPercent}%)."
            : $"Failed to apply profile '{profile.Name}'.";
    }

    [RelayCommand]
    private async Task ExportHtmlReportAsync()
    {
        SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
        HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
        string path = await _profileService.ExportDarkHtmlReportAsync(specs, snap, GlobalHealthScore);
        OptimizeStatus = $"Opened Obsidian HTML Report: {path}";
    }

    [RelayCommand]
    private async Task BackupPowerPlanAsync()
    {
        OptimizeStatus = await _profileService.BackupPowerPlanAsync();
    }

    [RelayCommand]
    private async Task RestorePowerPlanAsync()
    {
        OptimizeStatus = await _profileService.RestorePowerPlanAsync();
    }

    public void StartPolling()
    {
        if (!_preFlightRan)
        {
            _preFlightRan = true;
            _ = RunPreFlightAsync();
        }

        if (!_timer.IsEnabled)
        {
            _timer.Start();
            _ = RefreshAsync();
        }
    }

    public void StopPolling() => _timer.Stop();

    private async Task RunPreFlightAsync()
    {
        try
        {
            PreFlightReport report = await _preFlightService.RunStartupChecksAsync();
            MachineProfileStatus = report.SummaryText;
        }
        catch (Exception ex)
        {
            MachineProfileStatus = $"Startup check failed: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SmartOptimizeAsync()
    {
        if (IsOptimizing)
        {
            return;
        }

        IsOptimizing = true;
        OptimizeStatus = "Capping CPU boost, flushing RAM, closing background bloat, and cleaning caches...";
        try
        {
            OptimizationReport report = await _optimizationService.RunSmartOptimizeAsync(maxCpuPercent: 85);
            OptimizeStatus = report.SummaryText;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            OptimizeStatus = $"Optimization error: {ex.Message}";
        }
        finally
        {
            IsOptimizing = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_isSampling)
        {
            return;
        }

        _isSampling = true;
        try
        {
            HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());

            CpuName = snap.CpuName;
            CpuLoadPercent = snap.CpuLoadPercent;
            CpuTempDisplay = snap.CpuTempCelsius > 0 ? $"{snap.CpuTempCelsius:0.0} °C" : "N/A";
            CpuClockDisplay = snap.CpuClockMhz > 0 ? $"{snap.CpuClockMhz:0} MHz" : "N/A";
            CpuPowerDisplay = snap.CpuPowerWatts > 0 ? $"{snap.CpuPowerWatts:0.0} W" : "AC / Auto";
            CpuFanDisplay = snap.CpuFanRpm > 0 ? $"{snap.CpuFanRpm:0} RPM" : "Auto (EC)";

            GpuName = snap.GpuName;
            GpuLoadPercent = snap.GpuLoadPercent;
            GpuTempDisplay = snap.GpuTempCelsius > 0 ? $"{snap.GpuTempCelsius:0.0} °C" : "N/A";
            GpuVramDisplay = snap.GpuVramTotalMb > 0
                ? $"{snap.GpuVramUsedMb:0} / {snap.GpuVramTotalMb:0} MB"
                : "N/A";
            GpuSharedDisplay = snap.GpuSharedTotalGb > 0
                ? $"{snap.GpuSharedUsedMb / 1024.0:0.0} / {snap.GpuSharedTotalGb:0.0} GB"
                : "N/A";
            GpuFanDisplay = snap.GpuFanRpm > 0 ? $"{snap.GpuFanRpm:0} RPM" : "Auto (EC)";

            RamLoadPercent = snap.RamLoadPercent;
            RamUsageDisplay = snap.RamTotalGb > 0
                ? $"{snap.RamUsedGb:0.0} / {snap.RamTotalGb:0.0} GB"
                : "N/A";

            LastUpdated = $"Updated {DateTime.Now:HH:mm:ss}";
            TimeSpan up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            UptimeDisplay = $"Uptime: {(int)up.TotalHours:00}:{up.Minutes:00}:{up.Seconds:00}";
            ThermalBadge = snap.CpuTempCelsius >= 80 ? "HOT" : snap.CpuTempCelsius >= 65 ? "WARM" : "COOL";

            int tempPenalty = snap.CpuTempCelsius > 70 ? (int)Math.Min(35, (snap.CpuTempCelsius - 70) * 1.5) : 0;
            int ramPenalty = snap.RamLoadPercent > 80 ? (int)Math.Min(30, (snap.RamLoadPercent - 80) * 1.5) : 0;
            GlobalHealthScore = Math.Clamp(100 - tempPenalty - ramPenalty, 25, 100);

            if (snap.CpuTempCelsius > PeakCpuTempCelsius)
            {
                PeakCpuTempCelsius = snap.CpuTempCelsius;
            }
            if (snap.CpuClockMhz > PeakCpuClockMhz)
            {
                PeakCpuClockMhz = snap.CpuClockMhz;
            }

            if (AutoCoolGuardEnabled &&
                !_autoCoolTriggered &&
                (snap.CpuTempCelsius >= AutoCoolThresholdCelsiusSetting || snap.GpuTempCelsius >= AutoCoolThresholdCelsiusSetting))
            {
                _autoCoolTriggered = true;
                await _optimizationService.SetMaxCpuStateAsync(80);
                OptimizeStatus = $"Thermal Guard triggered ({Math.Max(snap.CpuTempCelsius, snap.GpuTempCelsius):0.0}°C) -> CPU capped at 80%.";
            }

            if (AutoRamWatchdogEnabled && snap.RamTotalGb > 0 && (snap.RamTotalGb - snap.RamUsedGb) < 1.5)
            {
                double freed = await _optimizationService.FlushRamAsync();
                OptimizeStatus = $"Auto-RAM Watchdog freed {freed:0.0} MB (Low free RAM detected).";
            }
        }
        finally
        {
            _isSampling = false;
        }
    }
}
