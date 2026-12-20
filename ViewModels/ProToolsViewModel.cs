using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// View model for Services, Gaming Registry Tweaks, Security Audit, Browser Cache Cleaner, and Developer Utilities.
/// </summary>
public partial class ProToolsViewModel : ObservableObject
{
    private readonly IProToolsService _proTools;
    private readonly IGamingTweaksService? _gamingTweaks;
    private readonly ISecurityAuditService? _securityAudit;
    private readonly IBrowserCacheService? _browserCache;
    private readonly IPowerUserService? _powerUser;
    private readonly ISettingsService? _settings;

    [ObservableProperty] private string _portToKill = "8080";
    [ObservableProperty] private string _hostsPreview = string.Empty;
    [ObservableProperty] private string _hagsStatus = "Unknown";
    [ObservableProperty] private bool _gameDvrDisabled;
    [ObservableProperty] private bool _rawMouseEnabled;
    [ObservableProperty] private bool _networkThrottlingDisabled;
    [ObservableProperty] private string _securitySummary = "Click Run Security Audit to inspect UAC, Firewall & Antivirus.";
    [ObservableProperty] private string _activeThemeName = "Cryo Cyan";
    [ObservableProperty] private string _statusMessage = "Pro Tools ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<WindowsServiceItem> Services { get; } = new();
    public ObservableCollection<SecurityCheckItem> SecurityChecks { get; } = new();
    public ObservableCollection<AppCacheCleanItem> CleanedAppCaches { get; } = new();
    public ObservableCollection<PathEntryItem> UserPathEntries { get; } = new();
    public ObservableCollection<ScheduledTaskItem> ScheduledTasks { get; } = new();
    public IReadOnlyList<string> ThemeNames { get; } = Helpers.ThemeHelper.Presets.Keys.ToList();

    public ProToolsViewModel(
        IProToolsService proTools,
        IGamingTweaksService? gamingTweaks = null,
        ISecurityAuditService? securityAudit = null,
        IBrowserCacheService? browserCache = null,
        IPowerUserService? powerUser = null,
        ISettingsService? settings = null)
    {
        _proTools = proTools;
        _gamingTweaks = gamingTweaks;
        _securityAudit = securityAudit;
        _browserCache = browserCache;
        _powerUser = powerUser;
        _settings = settings;
        if (_settings is not null)
        {
            ActiveThemeName = _settings.Load().ThemePreset;
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        Services.Clear();
        foreach (var s in _proTools.GetManagedServices())
        {
            Services.Add(s);
        }

        if (_gamingTweaks is not null)
        {
            GamingTweaksState st = _gamingTweaks.ReadState();
            GameDvrDisabled = st.GameDvrDisabled;
            RawMouseEnabled = st.RawMouseInputEnabled;
            NetworkThrottlingDisabled = st.NetworkThrottlingDisabled;
            HagsStatus = st.HagsStatus;
        }

        if (_powerUser is not null)
        {
            UserPathEntries.Clear();
            foreach (var p in _powerUser.InspectUserPath()) UserPathEntries.Add(p);
        }

        HostsPreview = _proTools.ReadHostsFile();
        StatusMessage = $"Loaded {Services.Count} managed services & {UserPathEntries.Count} PATH entries.";
    }

    [RelayCommand]
    private void SwitchTheme(string? themeName)
    {
        if (string.IsNullOrWhiteSpace(themeName)) return;
        if (Helpers.ThemeHelper.ApplyTheme(themeName))
        {
            ActiveThemeName = themeName;
            if (_settings is not null)
            {
                _settings.Save(_settings.Load() with { ThemePreset = themeName });
            }
            StatusMessage = $"Switched designer theme to '{themeName}'.";
        }
    }

    [RelayCommand]
    private void CleanBrokenPath()
    {
        if (_powerUser is null) return;
        StatusMessage = _powerUser.CleanBrokenUserPathEntries();
        Refresh();
    }

    [RelayCommand]
    private async Task LoadScheduledTasksAsync()
    {
        if (_powerUser is null) return;
        var tasks = await _powerUser.GetThirdPartyScheduledTasksAsync();
        ScheduledTasks.Clear();
        foreach (var t in tasks) ScheduledTasks.Add(t);
        StatusMessage = $"Found {ScheduledTasks.Count} third-party scheduled task(s).";
    }

    [RelayCommand]
    private async Task DisableScheduledTaskAsync(ScheduledTaskItem? task)
    {
        if (task is null || _powerUser is null) return;
        StatusMessage = await _powerUser.SetScheduledTaskEnabledAsync(task.TaskName, false);
        await LoadScheduledTasksAsync();
    }

    [RelayCommand]
    private void LaunchAdminTool(string? toolKey)
    {
        if (string.IsNullOrWhiteSpace(toolKey) || _powerUser is null) return;
        if (toolKey == "uefi")
        {
            var confirm = System.Windows.MessageBox.Show(
                "Reboot PC directly into UEFI/BIOS Firmware Setup in 5 seconds?",
                "PCMan — Reboot to BIOS",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);
            if (confirm != System.Windows.MessageBoxResult.Yes)
            {
                StatusMessage = "UEFI reboot cancelled.";
                return;
            }
        }
        StatusMessage = _powerUser.LaunchSystemTool(toolKey);
    }

    [RelayCommand]
    private void ApplyGamingTweaks()
    {
        if (_gamingTweaks is null) return;
        string m1 = _gamingTweaks.SetGameDvrDisabled(GameDvrDisabled);
        string m2 = _gamingTweaks.SetRawMouseInput(RawMouseEnabled);
        string m3 = _gamingTweaks.SetNetworkThrottlingDisabled(NetworkThrottlingDisabled);
        StatusMessage = $"{m1} | {m2} | {m3}";
    }

    [RelayCommand]
    private async Task RunSecurityAuditAsync()
    {
        if (_securityAudit is null) return;
        SecurityAuditReport rep = await _securityAudit.RunAuditAsync();
        SecuritySummary = rep.Summary;
        SecurityChecks.Clear();
        foreach (var c in rep.Checks)
        {
            SecurityChecks.Add(c);
        }
        StatusMessage = rep.Summary;
    }

    [RelayCommand]
    private async Task CleanBrowserCachesAsync()
    {
        if (_browserCache is null || IsBusy) return;
        IsBusy = true;
        try
        {
            StatusMessage = "Cleaning unlocked browser & app caches (passwords/cookies untouched)...";
            var results = await _browserCache.CleanAppCachesAsync();
            CleanedAppCaches.Clear();
            double totalMb = 0;
            int totalFiles = 0;
            foreach (var r in results)
            {
                CleanedAppCaches.Add(r);
                totalMb += r.FreedMb;
                totalFiles += r.FilesDeleted;
            }
            StatusMessage = $"Cleaned {totalFiles} browser/app cache files ({totalMb:0.0} MB freed).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleService(WindowsServiceItem? item)
    {
        if (item is null) return;
        _proTools.TryToggleService(item.ServiceName, out string msg);
        StatusMessage = msg;
        Refresh();
    }

    [RelayCommand]
    private void EnableDarkMode()
    {
        _proTools.TryToggleDarkMode(true, out string msg);
        StatusMessage = msg;
    }

    [RelayCommand]
    private void ShowFileExtensions()
    {
        _proTools.TryToggleFileExtensions(true, out string msg);
        StatusMessage = msg;
    }

    [RelayCommand]
    private void RestartExplorer()
    {
        _proTools.TryRestartExplorer(out string msg);
        StatusMessage = msg;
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
