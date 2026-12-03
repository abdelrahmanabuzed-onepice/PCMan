using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Displays detailed WMI hardware and OS inventory for the IT Specs page.
/// </summary>
public partial class ItSpecsViewModel : ObservableObject
{
    private readonly ISystemSpecsService _specsService;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _osName = "Loading...";
    [ObservableProperty] private string _osVersion = "-";
    [ObservableProperty] private string _architecture = "-";
    [ObservableProperty] private string _motherboard = "-";
    [ObservableProperty] private string _biosVersion = "-";
    [ObservableProperty] private string _cpuName = "-";
    [ObservableProperty] private string _cpuCoresThreads = "-";
    [ObservableProperty] private string _ramSummary = "-";
    [ObservableProperty] private string _gpuSummary = "-";
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<StorageDriveSpec> StorageDrives { get; } = new();
    public ObservableCollection<NetworkAdapterSpec> NetworkAdapters { get; } = new();

    public ItSpecsViewModel(ISystemSpecsService specsService)
    {
        _specsService = specsService;
    }

    [RelayCommand]
    private async Task LoadSpecsAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        StatusMessage = "Querying WMI hardware inventory...";
        try
        {
            SystemSpecs specs = await _specsService.GetSystemSpecsAsync();

            OsName = specs.OsName;
            OsVersion = specs.OsVersion;
            Architecture = specs.Architecture;
            Motherboard = $"{specs.MotherboardManufacturer} {specs.MotherboardProduct}".Trim();
            BiosVersion = specs.BiosVersion;
            CpuName = specs.CpuName;
            CpuCoresThreads = specs.CpuCoresThreads;
            RamSummary = specs.RamSummary;
            GpuSummary = specs.GpuSummary;

            StorageDrives.Clear();
            foreach (var d in specs.StorageDrives)
            {
                StorageDrives.Add(d);
            }

            NetworkAdapters.Clear();
            foreach (var a in specs.NetworkAdapters)
            {
                NetworkAdapters.Add(a);
            }

            StatusMessage = "Hardware inventory loaded.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"WMI query error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void CopySummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"OS: {OsName} ({OsVersion}, {Architecture})");
        sb.AppendLine($"Motherboard: {Motherboard} | BIOS: {BiosVersion}");
        sb.AppendLine($"CPU: {CpuName} ({CpuCoresThreads})");
        sb.AppendLine($"RAM: {RamSummary}");
        sb.AppendLine($"GPU: {GpuSummary}");
        Clipboard.SetText(sb.ToString());
        StatusMessage = "Specs summary copied to clipboard.";
    }
}
