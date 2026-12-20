using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Unified view model for Storage/SMART Health, Battery, Startup, Drivers Audit, Installed Apps, and Downloads Cleanup.
/// </summary>
public partial class SystemHubViewModel : ObservableObject
{
    private readonly IStorageService _storageService;
    private readonly IBatteryService _batteryService;
    private readonly IStartupService _startupService;
    private readonly IOptimizationService _optimizationService;
    private readonly ISystemInspectorService? _inspectorService;
    private List<InstalledAppItem> _allApps = new();

    [ObservableProperty] private string _batterySummary = "Checking battery...";
    [ObservableProperty] private string _batteryDetails = string.Empty;
    [ObservableProperty] private string _appSearchQuery = string.Empty;
    [ObservableProperty] private string _statusMessage = "Ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<DriveHealthItem> Drives { get; } = new();
    public ObservableCollection<DiskSmartHealthItem> SmartDisks { get; } = new();
    public ObservableCollection<LargeFileItem> LargeFiles { get; } = new();
    public ObservableCollection<DuplicateOrStaleFileItem> CleanupCandidates { get; } = new();
    public ObservableCollection<DriverAuditItem> KeyDrivers { get; } = new();
    public ObservableCollection<InstalledAppItem> InstalledApps { get; } = new();
    public ObservableCollection<StartupEntryItem> StartupEntries { get; } = new();

    public SystemHubViewModel(
        IStorageService storageService,
        IBatteryService batteryService,
        IStartupService startupService,
        IOptimizationService optimizationService,
        ISystemInspectorService? inspectorService = null)
    {
        _storageService = storageService;
        _batteryService = batteryService;
        _startupService = startupService;
        _optimizationService = optimizationService;
        _inspectorService = inspectorService;
    }

    partial void OnAppSearchQueryChanged(string value) => ApplyAppFilter();

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Drives.Clear();
            foreach (var d in _storageService.GetDrives()) Drives.Add(d);

            StartupEntries.Clear();
            foreach (var s in _startupService.GetStartupEntries()) StartupEntries.Add(s);

            BatteryHealthReport bat = await _batteryService.GetBatteryHealthAsync();
            if (bat.HasBattery)
            {
                BatterySummary = $"{bat.ChargePercent}% • {bat.PowerSource} • Wear: {bat.WearPercent}%";
                BatteryDetails = $"Discharge: {bat.DischargeWatts:0.0} W • Est. Runtime: {bat.EstimatedRuntime}";
            }
            else
            {
                BatterySummary = bat.PowerSource;
                BatteryDetails = "No internal battery detected.";
            }

            if (_inspectorService is not null)
            {
                var smart = await _inspectorService.GetDiskSmartHealthAsync();
                SmartDisks.Clear();
                foreach (var disk in smart) SmartDisks.Add(disk);
            }

            StatusMessage = $"Loaded {Drives.Count} drive(s), {SmartDisks.Count} SMART disk(s), and {StartupEntries.Count} startup entries.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanDriversAsync()
    {
        if (_inspectorService is null || IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Auditing GPU, Network, Audio & Storage drivers...";
            var drivers = await _inspectorService.GetKeyDriversAsync();
            KeyDrivers.Clear();
            foreach (var d in drivers) KeyDrivers.Add(d);
            int aged = drivers.Count(d => d.IsAged);
            StatusMessage = $"Audited {drivers.Count} key driver(s) ({aged} older than 2 years).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanInstalledAppsAsync()
    {
        if (_inspectorService is null || IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Reading installed Windows programs...";
            _allApps = (await _inspectorService.GetInstalledAppsAsync()).ToList();
            ApplyAppFilter();
            StatusMessage = $"Found {_allApps.Count} installed application(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void UninstallApp(InstalledAppItem? app)
    {
        if (app is null || _inspectorService is null) return;
        _inspectorService.TryLaunchUninstaller(app, out string msg);
        StatusMessage = msg;
    }

    [RelayCommand]
    private async Task ScanDuplicatesAndInstallersAsync()
    {
        if (_inspectorService is null || IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Scanning Downloads for exact SHA-256 duplicates & old installers (>30d)...";
            var found = await _inspectorService.ScanDownloadsCleanupAsync();
            CleanupCandidates.Clear();
            foreach (var f in found) CleanupCandidates.Add(f);
            double totalMb = found.Sum(f => f.SizeMb);
            StatusMessage = $"Found {found.Count} cleanup candidate(s) totaling {totalMb:0.0} MB.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void DeleteCleanupFile(DuplicateOrStaleFileItem? item)
    {
        if (item is null || _inspectorService is null) return;
        if (_inspectorService.TryDeleteFile(item.FullPath, out string msg))
        {
            CleanupCandidates.Remove(item);
        }
        StatusMessage = msg;
    }

    private void ApplyAppFilter()
    {
        InstalledApps.Clear();
        IEnumerable<InstalledAppItem> items = string.IsNullOrWhiteSpace(AppSearchQuery)
            ? _allApps
            : _allApps.Where(a =>
                a.Name.Contains(AppSearchQuery, StringComparison.OrdinalIgnoreCase) ||
                a.Publisher.Contains(AppSearchQuery, StringComparison.OrdinalIgnoreCase));
        foreach (var a in items) InstalledApps.Add(a);
    }

    [RelayCommand]
    private async Task ScanLargeFilesAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Scanning user folders for files > 100 MB...";
            var files = await _storageService.FindLargeFilesAsync(100, 15);
            LargeFiles.Clear();
            foreach (var f in files) LargeFiles.Add(f);
            StatusMessage = $"Found {LargeFiles.Count} large file(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void EmptyRecycleBin()
    {
        bool ok = _storageService.EmptyRecycleBin();
        StatusMessage = ok ? "Recycle Bin emptied." : "Recycle Bin already empty or restricted.";
        _ = RefreshAllAsync();
    }

    [RelayCommand]
    private async Task CleanSystemCachesAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var (mb, count) = await _storageService.CleanUpdateAndShaderCachesAsync();
            StatusMessage = $"Cleaned {count} update/shader/prefetch files ({mb:0.0} MB freed).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EnableTravelBatterySaverAsync()
    {
        bool ok = await _optimizationService.SetMaxCpuStateAsync(60);
        StatusMessage = ok ? "Travel Battery Saver ON: CPU capped at 60%." : "Could not apply Travel Battery Saver.";
    }

    [RelayCommand]
    private async Task OpenBatteryReportAsync() => StatusMessage = await _batteryService.GenerateBatteryReportAsync();

    [RelayCommand]
    private void RemoveStartupItem(StartupEntryItem? item)
    {
        if (item is null) return;
        bool ok = _startupService.RemoveStartupEntry(item);
        StatusMessage = ok ? $"Removed startup entry: {item.Name}" : $"Could not remove {item.Name} (permission required).";
        _ = RefreshAllAsync();
    }
}
