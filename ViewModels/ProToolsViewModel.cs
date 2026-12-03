using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// View model for Services, Shell/Display, and Developer Utilities (v1.14.0 - v1.16.0).
/// </summary>
public partial class ProToolsViewModel : ObservableObject
{
    private readonly IProToolsService _proTools;

    [ObservableProperty] private string _portToKill = "8080";
    [ObservableProperty] private string _hostsPreview = string.Empty;
    [ObservableProperty] private string _statusMessage = "Pro Tools ready.";

    public ObservableCollection<WindowsServiceItem> Services { get; } = new();

    public ProToolsViewModel(IProToolsService proTools)
    {
        _proTools = proTools;
    }

    [RelayCommand]
    private void Refresh()
    {
        Services.Clear();
        foreach (var s in _proTools.GetManagedServices())
        {
            Services.Add(s);
        }

        HostsPreview = _proTools.ReadHostsFile();
        StatusMessage = $"Loaded {Services.Count} managed services.";
    }

    [RelayCommand]
    private void ToggleService(WindowsServiceItem? item)
    {
        if (item is null)
        {
            return;
        }

        _proTools.TryToggleService(item.ServiceName, out string msg);
        StatusMessage = msg;
        Refresh();
    }

    [RelayCommand]
    private void EnableDarkMode()
    {
        _proTools.ToggleDarkMode(true);
        StatusMessage = "Windows Dark Mode enabled.";
    }

    [RelayCommand]
    private void ShowFileExtensions()
    {
        _proTools.ToggleFileExtensions(true);
        StatusMessage = "File extensions visible in Explorer.";
    }

    [RelayCommand]
    private void RestartExplorer()
    {
        _proTools.RestartExplorer();
        StatusMessage = "Restarted Windows Explorer.";
    }

    [RelayCommand]
    private void OpenDisplaySettings() => Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true });

    [RelayCommand]
    private async Task KillPortAsync()
    {
        if (!int.TryParse(PortToKill, out int port) || port < 1 || port > 65535)
        {
            StatusMessage = "Enter a valid TCP port (1-65535).";
            return;
        }

        StatusMessage = await _proTools.KillProcessOnPortAsync(port);
    }

    [RelayCommand]
    private async Task HashFileAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Select File for SHA-256 Verification" };
        if (dlg.ShowDialog() == true)
        {
            string sha = await _proTools.ComputeSha256Async(dlg.FileName);
            StatusMessage = $"SHA-256: {sha}";
        }
    }
}
