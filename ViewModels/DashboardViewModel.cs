using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Live telemetry, sparklines, session stats, Global Health Score, Profiles, and Smart Optimize view model.
/// </summary>
public partial class DashboardViewModel : ObservableObject, IDisposable
{
    private const int MaxSparklineSamples = 40;

    /// <summary>Temperature drop below the trigger that must be reached before the thermal guard releases.</summary>
    private const double ThermalGuardReleaseHysteresisCelsius = 6.0;

    /// <summary>Free-RAM headroom above the watchdog floor that re-arms it after a flush.</summary>
    private const double RamWatchdogRearmHeadroomGb = 0.5;

    /// <summary>Minimum gap between automatic RAM flushes so a low-RAM machine is not flushed on every poll.</summary>
    private const int RamWatchdogCooldownMinutes = 5;

    private readonly IHardwareMonitorService _hardwareService;
    private readonly IOptimizationService _optimizationService;
    private readonly IPreFlightService _preFlightService;
    private readonly IProfileAndReportService _profileService;
    private readonly ISystemSpecsService _specsService;
    private readonly ISettingsService? _settingsService;
    private readonly IGameDetectorService? _gameDetectorService;
    private readonly IActivityLogService? _activityLogService;
    private readonly IUpdateService? _updateService;
    private readonly ITelemetryRecorderService? _telemetryRecorder;
    private readonly DispatcherTimer _timer;
    private readonly List<double> _cpuLoadHistory = new(MaxSparklineSamples);
    private readonly List<double> _gpuLoadHistory = new(MaxSparklineSamples);
    private readonly List<double> _ramLoadHistory = new(MaxSparklineSamples);
    private double _tempSum;
    private int _tempSamples;
    private double _minCpuTempCelsius = double.MaxValue;
    private double _peakRamUsedGb;
    private string? _activeDetectedGame;
    private DateTime _lastAutoMaintenance = DateTime.Now;
    private bool _isSampling;
    private bool _autoCoolTriggered;
    private bool _ramWatchdogArmed = true;
    private DateTime _lastRamWatchdogRun = DateTime.MinValue;
    private bool _preFlightRan;
    private bool _disposed;

    internal Func<DateTime> UtcNowProvider { get; set; } = static () => DateTime.UtcNow;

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
    [ObservableProperty] private string _chassisTempDisplay = "N/A";
    [ObservableProperty] private string _coolingZoneDisplay = "GPU Core: N/A";

    [ObservableProperty] private double _ramLoadPercent;
    [ObservableProperty] private string _ramUsageDisplay = "-- / -- GB";

    [ObservableProperty] private bool _autoCoolGuardEnabled = true;
    [ObservableProperty] private bool _autoRamWatchdogEnabled = true;
    [ObservableProperty] private double _autoCoolThresholdCelsiusSetting = 82.0;
    [ObservableProperty] private double _ramWatchdogMinFreeGb = 1.5;
    [ObservableProperty] private int _pollingIntervalMs = 1500;
    [ObservableProperty] private bool _autoGameBoostEnabled = true;
    [ObservableProperty] private int _autoMaintenanceMinutes;
    [ObservableProperty] private string _detectedGameStatus = "No active game detected";
    [ObservableProperty] private double _peakCpuTempCelsius;
    [ObservableProperty] private double _peakCpuClockMhz;
    [ObservableProperty] private bool _isOptimizing;
    [ObservableProperty] private string _machineProfileStatus = "Running startup hardware & privilege checks...";
    [ObservableProperty] private string _optimizeStatus = "Auto Thermal Guard active (82°C threshold).";
    [ObservableProperty] private string _uptimeDisplay = "Uptime: 00:00:00";
    [ObservableProperty] private string _thermalBadge = "COOL";
    [ObservableProperty] private string _thermalBadgeColor = "#00E5FF";
    [ObservableProperty] private double _fanSpeedRatio = 1.0;
    [ObservableProperty] private int _globalHealthScore;
    [ObservableProperty] private string _globalHealthDisplay = "HEALTH --/100";
    [ObservableProperty] private string _sessionStatsSummary = "Session Stats: Collecting samples...";
    [ObservableProperty] private bool _isRecordingTelemetry;
    [ObservableProperty] private string _telemetryRecordButtonText = "Record CSV";
    [ObservableProperty] private string _telemetryRecordStatus = "CSV Recorder: Idle";
    [ObservableProperty] private PointCollection _cpuLoadSparkline = new();
    [ObservableProperty] private PointCollection _gpuLoadSparkline = new();
    [ObservableProperty] private PointCollection _ramLoadSparkline = new();
    [ObservableProperty] private string _cpuTrendDisplay = "▬ Stable";
    [ObservableProperty] private string _cpuTrendColor = "#94A3B8";
    [ObservableProperty] private string _gpuTrendDisplay = "▬ Stable";
    [ObservableProperty] private string _gpuTrendColor = "#94A3B8";
    [ObservableProperty] private string _ramTrendDisplay = "▬ Stable";
    [ObservableProperty] private string _ramTrendColor = "#94A3B8";
    [ObservableProperty] private string _lastUpdated = "Waiting for telemetry...";

    public ObservableCollection<ProfilePreset> Profiles { get; } = new();
    public ObservableCollection<ActivityLogEntry> RecentActivity { get; } = new();

    public DashboardViewModel(
        IHardwareMonitorService hardwareService,
        IOptimizationService optimizationService,
        IPreFlightService preFlightService,
        IProfileAndReportService profileService,
        ISystemSpecsService specsService,
        ISettingsService? settingsService = null,
        IGameDetectorService? gameDetectorService = null,
        IActivityLogService? activityLogService = null,
        IUpdateService? updateService = null,
        ITelemetryRecorderService? telemetryRecorder = null)
    {
        _hardwareService = hardwareService;
        _optimizationService = optimizationService;
        _preFlightService = preFlightService;
        _profileService = profileService;
        _specsService = specsService;
        _settingsService = settingsService;
        _gameDetectorService = gameDetectorService;
        _activityLogService = activityLogService;
        _updateService = updateService;
        _telemetryRecorder = telemetryRecorder;

        if (_settingsService is not null)
        {
            AppSettings saved = _settingsService.Load();
            AutoCoolGuardEnabled = saved.AutoCoolGuardEnabled;
            AutoCoolThresholdCelsiusSetting = saved.AutoCoolThresholdCelsius;
            AutoRamWatchdogEnabled = saved.AutoRamWatchdogEnabled;
            RamWatchdogMinFreeGb = saved.RamWatchdogMinFreeGb;
            PollingIntervalMs = saved.PollingIntervalMs;
            AutoGameBoostEnabled = saved.AutoGameBoostEnabled;
            AutoMaintenanceMinutes = saved.AutoMaintenanceMinutes;
            OptimizeStatus = $"Auto Thermal Guard active ({AutoCoolThresholdCelsiusSetting:0}°C threshold).";
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Clamp(PollingIntervalMs, 1000, 10000)) };
        _timer.Tick += OnPollTimerTick;

        foreach (var p in _profileService.LoadProfiles())
        {
            Profiles.Add(p);
        }

        if (_activityLogService is not null)
        {
            foreach (var oldEntry in _activityLogService.GetRecent(14))
            {
                RecentActivity.Add(oldEntry);
            }
        }

        LogActivity("System", "PCMan Cryo Pro initialized.");
    }

    private async void OnPollTimerTick(object? sender, EventArgs e)
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            // Belt-and-suspenders: never allow an async void dispatcher tick to crash the process.
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Telemetry refresh failed: {ex.Message}");
        }
    }

    partial void OnAutoCoolGuardEnabledChanged(bool value)
    {
        if (!value && _autoCoolTriggered)
        {
            _autoCoolTriggered = false;
            const string msg = "Thermal Guard disabled -> previous CPU cap restored.";
            OptimizeStatus = msg;
            LogActivity("AutoPilot", msg);
            _ = RestoreCapOnDisableAsync();
        }
    }

    private async Task RestoreCapOnDisableAsync()
    {
        try
        {
            await _optimizationService.RestoreCpuCapAsync();
        }
        catch (Exception ex)
        {
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Thermal Guard restore failed: {ex.Message}");
        }
    }

    partial void OnPollingIntervalMsChanged(int value)
    {
        if (_timer is not null)
        {
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(value, 1000, 10000));
        }
    }

    [RelayCommand]
    private void SaveSettings()
    {
        if (_settingsService is null)
        {
            return;
        }

        AppSettings current = _settingsService.Load();
        _settingsService.Save(current with
        {
            AutoCoolGuardEnabled = AutoCoolGuardEnabled,
            AutoCoolThresholdCelsius = AutoCoolThresholdCelsiusSetting,
            AutoRamWatchdogEnabled = AutoRamWatchdogEnabled,
            RamWatchdogMinFreeGb = RamWatchdogMinFreeGb,
            PollingIntervalMs = PollingIntervalMs,
            AutoGameBoostEnabled = AutoGameBoostEnabled,
            AutoMaintenanceMinutes = AutoMaintenanceMinutes
        });

        OptimizeStatus = $"Saved settings (Thermal {AutoCoolThresholdCelsiusSetting:0}°C, RAM Guard {RamWatchdogMinFreeGb:0.0} GB, Poll {PollingIntervalMs} ms).";
        LogActivity("Settings", OptimizeStatus);
    }

    [RelayCommand]
    private void ClearActivityLog()
    {
        _activityLogService?.Clear();
        RecentActivity.Clear();
    }

    private void LogActivity(string category, string message)
    {
        _activityLogService?.Record(category, message);
        var entry = new ActivityLogEntry(DateTime.Now, category, message);
        RecentActivity.Insert(0, entry);
        while (RecentActivity.Count > 15)
        {
            RecentActivity.RemoveAt(RecentActivity.Count - 1);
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
        try
        {
            SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
            HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
            string path = await _profileService.ExportDarkHtmlReportAsync(specs, snap, GlobalHealthScore);
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Opened Obsidian HTML Report: {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"HTML export blocked: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportJsonInventoryAsync()
    {
        try
        {
            SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
            HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
            string path = await _profileService.ExportJsonInventoryAsync(specs, snap);
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Exported JSON Inventory: {path}");
            LogActivity("Report", OptimizeStatus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"JSON export blocked: {ex.Message}");
        }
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

    [RelayCommand]
    private void ResetSessionStats()
    {
        _cpuLoadHistory.Clear();
        _gpuLoadHistory.Clear();
        _ramLoadHistory.Clear();
        _tempSum = 0;
        _tempSamples = 0;
        _minCpuTempCelsius = double.MaxValue;
        _peakRamUsedGb = 0;
        PeakCpuTempCelsius = 0;
        PeakCpuClockMhz = 0;
        CpuLoadSparkline = new PointCollection();
        GpuLoadSparkline = new PointCollection();
        RamLoadSparkline = new PointCollection();
        SessionStatsSummary = "Session Stats: Reset — collecting fresh samples...";
    }

    [RelayCommand]
    private void ToggleTelemetryRecording()
    {
        if (_telemetryRecorder is null)
        {
            TelemetryRecordStatus = "CSV Recorder unavailable.";
            return;
        }

        if (_telemetryRecorder.IsRecording)
        {
            string summary = _telemetryRecorder.StopRecording();
            IsRecordingTelemetry = false;
            TelemetryRecordButtonText = "Record CSV";
            TelemetryRecordStatus = $"CSV Saved ({_telemetryRecorder.RecordedSamples} rows)";
            OptimizeStatus = summary;
            LogActivity("Telemetry", summary);
        }
        else
        {
            try
            {
                string path = _telemetryRecorder.StartRecording();
                IsRecordingTelemetry = true;
                TelemetryRecordButtonText = "Stop Rec";
                TelemetryRecordStatus = $"Recording CSV (0 rows) -> {Path.GetFileName(path)}";
                OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Started live CSV telemetry recording: {path}");
                LogActivity("Telemetry", $"Started CSV recording: {Path.GetFileName(path)}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                IsRecordingTelemetry = false;
                TelemetryRecordButtonText = "Record CSV";
                TelemetryRecordStatus = "CSV Blocked";
                string err = DiagnosticLogHelper.SanitizeLogText($"CSV recording blocked: {ex.Message}");
                OptimizeStatus = err;
                LogActivity("Telemetry", err);
            }
        }
    }

    [RelayCommand]
    private void OpenTelemetryLogsFolder()
    {
        if (_telemetryRecorder is null) return;
        try
        {
            Directory.CreateDirectory(_telemetryRecorder.LogsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", _telemetryRecorder.LogsDirectory) { UseShellExecute = true });
        }
        catch { }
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnPollTimerTick;
    }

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
    private async Task CheckForUpdatesAsync()
    {
        if (_updateService is null) return;
        OptimizeStatus = "Checking GitHub Releases for updates...";
        UpdateCheckResult res = await _updateService.CheckForUpdatesAsync();
        OptimizeStatus = res.Message;
        LogActivity("Updater", res.Message);
        if (res.UpdateAvailable &&
            Uri.TryCreate(res.ReleaseUrl, UriKind.Absolute, out Uri? releaseUri) &&
            releaseUri.Scheme == Uri.UriSchemeHttps &&
            releaseUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Process.Start(new ProcessStartInfo(releaseUri.AbsoluteUri) { UseShellExecute = true });
            }
            catch { }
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
            HardwareSnapshot before = await Task.Run(() => _hardwareService.GetSnapshot());
            OptimizationReport report = await _optimizationService.RunSmartOptimizeAsync(maxCpuPercent: 85);
            HardwareSnapshot after = await Task.Run(() => _hardwareService.GetSnapshot());
            OptimizationDiffSummary diff = Services.UpdateService.BuildOptimizationDiff(before, after);
            OptimizeStatus = $"{report.SummaryText}  •  {diff.FormattedSummary}";
            LogActivity("Optimize", OptimizeStatus);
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
        if (_isSampling || _disposed)
        {
            return;
        }

        _isSampling = true;
        try
        {
            HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());

            CpuName = snap.CpuName;
            CpuLoadPercent = snap.CpuLoadPercent;
            CpuTempDisplay = SystemMetricsHelper.FormatTemperature(snap.CpuTempCelsius);
            CpuClockDisplay = SystemMetricsHelper.FormatClockMhz(snap.CpuClockMhz);
            CpuPowerDisplay = SystemMetricsHelper.FormatPowerWatts(snap.CpuPowerWatts);
            CpuFanDisplay = SystemMetricsHelper.FormatFanRpm(snap.CpuFanRpm);

            GpuName = snap.GpuName;
            GpuLoadPercent = snap.GpuLoadPercent;
            GpuTempDisplay = SystemMetricsHelper.FormatTemperature(snap.GpuTempCelsius);
            GpuVramDisplay = SystemMetricsHelper.FormatVram(snap.GpuVramUsedMb, snap.GpuVramTotalMb);
            GpuSharedDisplay = SystemMetricsHelper.FormatSharedGpuMemory(snap.GpuSharedUsedMb, snap.GpuSharedTotalGb);
            GpuFanDisplay = SystemMetricsHelper.FormatFanRpm(snap.GpuFanRpm);
            ChassisTempDisplay = SystemMetricsHelper.FormatTemperature(snap.ChassisTempCelsius);
            CoolingZoneDisplay = snap.ChassisTempCelsius > 0
                ? $"Chassis Zone: {ChassisTempDisplay}"
                : $"GPU Core: {GpuTempDisplay}";

            RamLoadPercent = snap.RamLoadPercent;
            RamUsageDisplay = SystemMetricsHelper.FormatRamUsage(snap.RamUsedGb, snap.RamTotalGb);

            LastUpdated = $"Updated {DateTime.Now:HH:mm:ss}";
            TimeSpan up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            UptimeDisplay = SystemMetricsHelper.FormatUptime(up);
            ThermalBadge = SystemMetricsHelper.ClassifyThermalStatus(snap.CpuTempCelsius);
            ThermalBadgeColor = SparklineHelper.GetThermalHexColor(snap.CpuTempCelsius);
            FanSpeedRatio = SparklineHelper.ComputeFanSpeedRatio(snap.CpuTempCelsius, snap.CpuLoadPercent);

            GlobalHealthScore = SystemMetricsHelper.ComputeHealthScore(snap.CpuTempCelsius, snap.RamLoadPercent);
            GlobalHealthDisplay = $"HEALTH {GlobalHealthScore}/100";

            if (_telemetryRecorder is { IsRecording: true } activeRecorder)
            {
                int scoreCopy = GlobalHealthScore;
                await Task.Run(() => activeRecorder.RecordSample(snap, scoreCopy));
                TelemetryRecordStatus = $"Recording CSV ({activeRecorder.RecordedSamples} rows)";
            }

            AppendSparklineSample(_cpuLoadHistory, snap.CpuLoadPercent);
            AppendSparklineSample(_gpuLoadHistory, snap.GpuLoadPercent);
            AppendSparklineSample(_ramLoadHistory, snap.RamLoadPercent);
            var cpuSnap = SparklineHelper.SnapshotSamples(_cpuLoadHistory);
            var gpuSnap = SparklineHelper.SnapshotSamples(_gpuLoadHistory);
            var ramSnap = SparklineHelper.SnapshotSamples(_ramLoadHistory);
            CpuLoadSparkline = ToPointCollection(cpuSnap, 220, 34);
            GpuLoadSparkline = ToPointCollection(gpuSnap, 220, 34);
            RamLoadSparkline = ToPointCollection(ramSnap, 220, 34);
            (CpuTrendDisplay, CpuTrendColor) = SparklineHelper.ComputeTrendIndicator(cpuSnap);
            (GpuTrendDisplay, GpuTrendColor) = SparklineHelper.ComputeTrendIndicator(gpuSnap);
            (RamTrendDisplay, RamTrendColor) = SparklineHelper.ComputeTrendIndicator(ramSnap);

            if (snap.CpuTempCelsius > 0)
            {
                _tempSum += snap.CpuTempCelsius;
                _tempSamples++;
                if (snap.CpuTempCelsius < _minCpuTempCelsius) _minCpuTempCelsius = snap.CpuTempCelsius;
                if (snap.CpuTempCelsius > PeakCpuTempCelsius) PeakCpuTempCelsius = snap.CpuTempCelsius;
            }
            if (snap.CpuClockMhz > PeakCpuClockMhz)
            {
                PeakCpuClockMhz = snap.CpuClockMhz;
            }
            if (snap.RamUsedGb > _peakRamUsedGb)
            {
                _peakRamUsedGb = snap.RamUsedGb;
            }

            double avgTemp = _tempSamples > 0 ? _tempSum / _tempSamples : 0;
            double safeMinTemp = _minCpuTempCelsius == double.MaxValue ? 0 : _minCpuTempCelsius;
            SessionStatsSummary = SparklineHelper.FormatSessionStats(
                safeMinTemp, avgTemp, PeakCpuTempCelsius, PeakCpuClockMhz, _peakRamUsedGb, _cpuLoadHistory.Count);

            string? guardNotice = null;
            double hottestCelsius = Math.Max(snap.CpuTempCelsius, snap.GpuTempCelsius);

            if (AutoCoolGuardEnabled)
            {
                if (!_autoCoolTriggered && hottestCelsius >= AutoCoolThresholdCelsiusSetting)
                {
                    _autoCoolTriggered = true;
                    await _optimizationService.SetMaxCpuStateAsync(80);
                    guardNotice = $"Thermal Guard triggered ({hottestCelsius:0.0}°C) -> CPU capped at 80%.";
                    LogActivity("AutoPilot", guardNotice);
                }
                else if (_autoCoolTriggered &&
                         hottestCelsius > 0 &&
                         hottestCelsius <= AutoCoolThresholdCelsiusSetting - ThermalGuardReleaseHysteresisCelsius)
                {
                    // Hysteresis: release only after a real cooldown, and give the CPU its previous cap back.
                    _autoCoolTriggered = false;
                    await _optimizationService.RestoreCpuCapAsync();
                    guardNotice = $"Thermal Guard released ({hottestCelsius:0.0}°C) -> previous CPU cap restored.";
                    LogActivity("AutoPilot", guardNotice);
                }
            }
            else if (_autoCoolTriggered)
            {
                _autoCoolTriggered = false;
                await _optimizationService.RestoreCpuCapAsync();
                guardNotice = "Thermal Guard disabled -> previous CPU cap restored.";
                LogActivity("AutoPilot", guardNotice);
            }

            if (AutoRamWatchdogEnabled && snap.RamTotalGb > 0)
            {
                double freeGb = snap.RamTotalGb - snap.RamUsedGb;
                if (freeGb >= RamWatchdogMinFreeGb + RamWatchdogRearmHeadroomGb)
                {
                    _ramWatchdogArmed = true;
                }

                DateTime nowUtc = UtcNowProvider();
                bool cooldownElapsed =
                    (nowUtc - _lastRamWatchdogRun).TotalMinutes >= RamWatchdogCooldownMinutes;
                if (_ramWatchdogArmed && freeGb < RamWatchdogMinFreeGb && cooldownElapsed)
                {
                    _ramWatchdogArmed = false;
                    _lastRamWatchdogRun = nowUtc;
                    double freed = await _optimizationService.FlushRamAsync();
                    string ramNotice = $"Auto-RAM Watchdog freed {freed:0.0} MB (Low free RAM detected).";
                    guardNotice = guardNotice is null ? ramNotice : $"{guardNotice} | {ramNotice}";
                    LogActivity("AutoPilot", ramNotice);
                }
            }

            if (AutoGameBoostEnabled && _gameDetectorService is not null)
            {
                string? detected = await Task.Run(() => _gameDetectorService.DetectRunningGameName());
                if (detected is not null && _activeDetectedGame is null)
                {
                    _activeDetectedGame = detected;
                    DetectedGameStatus = $"Auto-Boost Active: {detected}";
                    await _optimizationService.SetGamingStabilityModeAsync(true);
                    string msg = $"Auto-Game Boost enabled for {detected}.";
                    guardNotice = guardNotice is null ? msg : $"{guardNotice} | {msg}";
                    LogActivity("GameBoost", msg);
                }
                else if (detected is null && _activeDetectedGame is not null)
                {
                    string prev = _activeDetectedGame;
                    _activeDetectedGame = null;
                    DetectedGameStatus = "No active game detected";
                    await _optimizationService.SetGamingStabilityModeAsync(false);
                    LogActivity("GameBoost", $"{prev} exited -> Restored cool/balanced CPU state.");
                }
            }

            if (AutoMaintenanceMinutes > 0 && (DateTime.Now - _lastAutoMaintenance).TotalMinutes >= AutoMaintenanceMinutes)
            {
                _lastAutoMaintenance = DateTime.Now;
                double freedMb = await _optimizationService.FlushRamAsync();
                var (cacheMb, _) = await _optimizationService.ClearTempCachesAsync();
                LogActivity("Maintenance", $"Scheduled maintenance freed {freedMb:0.0} MB RAM & {cacheMb:0.0} MB temp cache.");
            }

            if (guardNotice is not null)
            {
                OptimizeStatus = guardNotice;
            }
        }
        catch (Exception ex)
        {
            OptimizeStatus = DiagnosticLogHelper.SanitizeLogText($"Telemetry refresh failed: {ex.Message}");
        }
        finally
        {
            _isSampling = false;
        }
    }

    private static void AppendSparklineSample(List<double> list, double value)
    {
        if (list.Count >= MaxSparklineSamples)
        {
            list.RemoveAt(0);
        }

        list.Add(double.IsFinite(value) ? value : 0);
    }

    private static PointCollection ToPointCollection(IReadOnlyList<double> samples, double width, double height)
    {
        var coords = SparklineHelper.ComputeCoordinates(samples, width, height, 0, 100);
        var collection = new PointCollection(coords.Count);
        foreach (var (x, y) in coords)
        {
            collection.Add(new Point(x, y));
        }

        collection.Freeze();
        return collection;
    }
}
