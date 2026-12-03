using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Unified view model for Storage Health (v1.3.0), Battery Intelligence (v1.4.0), and Startup Manager (v1.5.0).
/// </summary>
public partial class SystemHubViewModel : ObservableObject
{
    private readonly IStorageService _storageService;
    private readonly IBatteryService _batteryService;
    private readonly IStartupService _startupService;
    private readonly IOptimizationService _optimizationService;

    [ObservableProperty] private string _batterySummary = "Checking battery...";
    [ObservableProperty] private string _batteryDetails = string.Empty;
    [ObservableProperty] private string _statusMessage = "Ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<DriveHealthItem> Drives { get; } = new();
    public ObservableCollection<LargeFileItem> LargeFiles { get; } = new();
    public ObservableCollection<StartupEntryItem> StartupEntries { get; } = new();

    public SystemHubViewModel(
        IStorageService storageService,
        IBatteryService batteryService,
        IStartupService startupService,
        IOptimizationService optimizationService)
    {
        _storageService = storageService;
        _batteryService = batteryService;
        _startupService = startupService;
        _optimizationService = optimizationService;
    }

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            Drives.Clear();
            foreach (var d in _storageService.GetDrives())
            {
                Drives.Add(d);
            }

            StartupEntries.Clear();
            foreach (var s in _startupService.GetStartupEntries())
            {
                StartupEntries.Add(s);
            }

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

            StatusMessage = $"Loaded {Drives.Count} drive(s) and {StartupEntries.Count} startup entries.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanLargeFilesAsync()
    {
        StatusMessage = "Scanning user folders for files > 100 MB...";
        var files = await _storageService.FindLargeFilesAsync(100, 15);
        LargeFiles.Clear();
        foreach (var f in files)
        {
            LargeFiles.Add(f);
        }

        StatusMessage = $"Found {LargeFiles.Count} large file(s).";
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
        var (mb, count) = await _storageService.CleanUpdateAndShaderCachesAsync();
        StatusMessage = $"Cleaned {count} update/shader/prefetch files ({mb:0.0} MB freed).";
    }

    [RelayCommand]
    private async Task EnableTravelBatterySaverAsync()
    {
        bool ok = await _optimizationService.SetMaxCpuStateAsync(60);
        StatusMessage = ok
            ? "Travel Battery Saver ON: CPU capped at 60%."
            : "Could not apply Travel Battery Saver.";
    }

    [RelayCommand]
    private async Task OpenBatteryReportAsync()
    {
        StatusMessage = await _batteryService.GenerateBatteryReportAsync();
    }

    [RelayCommand]
    private void RemoveStartupItem(StartupEntryItem? item)
    {
        if (item is null)
        {
            return;
        }

        bool ok = _startupService.RemoveStartupEntry(item);
        StatusMessage = ok ? $"Removed startup entry: {item.Name}" : $"Could not remove {item.Name} (permission required).";
        _ = RefreshAllAsync();
    }
}
