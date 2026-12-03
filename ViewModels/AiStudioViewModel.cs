using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Scans Windows System/Application logs and prepares a ready-to-paste diagnostic bundle for any AI assistant.
/// </summary>
public partial class AiStudioViewModel : ObservableObject
{
    private readonly IDiagnosticsService _diagService;
    private readonly IHardwareMonitorService _hardwareService;
    private readonly ISystemSpecsService _specsService;
    private readonly IPrivacyService _privacyService;

    [ObservableProperty] private string _statusMessage = "Scan Windows logs to copy a clean summary for any AI.";
    [ObservableProperty] private string _privacyStatus = "Privacy Audit ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<SystemEventItem> ScannedLogs { get; } = new();

    public AiStudioViewModel(
        IDiagnosticsService diagService,
        IHardwareMonitorService hardwareService,
        ISystemSpecsService specsService,
        IPrivacyService privacyService)
    {
        _diagService = diagService;
        _hardwareService = hardwareService;
        _specsService = specsService;
        _privacyService = privacyService;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var events = await _diagService.GetRecentSystemErrorsAsync(20);
            ScannedLogs.Clear();
            foreach (var e in events)
            {
                ScannedLogs.Add(e);
            }

            PrivacyStatus = $"Privacy Clean Score: {_privacyService.GetPrivacyCleanScore()}%";
            StatusMessage = $"Scanned {ScannedLogs.Count} recent Windows System error(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Log scan failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CopyAiPromptAsync()
    {
        try
        {
            string bundle = await BuildDiagnosticBundleAsync();
            Clipboard.SetText(bundle);
            StatusMessage = "Copied Windows Logs + Hardware Snapshot to Clipboard! Paste it into any AI.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to copy diagnostic bundle: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveLogBundleAsync()
    {
        try
        {
            string bundle = await BuildDiagnosticBundleAsync();
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                $"PCMan_AI_LogBundle_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            await File.WriteAllTextAsync(path, bundle, Encoding.UTF8);
            StatusMessage = $"Saved log bundle to Desktop: {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Failed to save log bundle: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task CleanPrivacyTracesAsync()
    {
        try
        {
            PrivacyCleanReport rep = await _privacyService.CleanAllTracesAsync();
            PrivacyStatus = $"Cleaned {rep.RecentFilesCleared} recent, {rep.ThumbnailFilesCleared} thumbs, {rep.WerDumpsCleared} WER dumps ({rep.FreedMb:0.0} MB) | Score: {_privacyService.GetPrivacyCleanScore()}%";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Privacy cleanup failed: {ex.Message}";
        }
    }

    private async Task<string> BuildDiagnosticBundleAsync()
    {
        SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
        HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
        if (ScannedLogs.Count == 0)
        {
            await RefreshAsync();
        }

        var sb = new StringBuilder();
        sb.AppendLine("Analyze my Windows PC issue using the hardware & Windows Event Log below:");
        sb.AppendLine($"OS: {specs.OsName} ({specs.OsVersion}, {specs.Architecture})");
        sb.AppendLine($"CPU: {snap.CpuName} | Load: {snap.CpuLoadPercent}% | Temp: {snap.CpuTempCelsius}C | Clock: {snap.CpuClockMhz} MHz");
        sb.AppendLine($"GPU: {snap.GpuName} | Load: {snap.GpuLoadPercent}% | VRAM: {snap.GpuVramUsedMb}/{snap.GpuVramTotalMb} MB");
        sb.AppendLine($"RAM: {snap.RamUsedGb}/{snap.RamTotalGb} GB ({snap.RamLoadPercent}%)");
        sb.AppendLine();
        sb.AppendLine("--- Recent Windows System Errors ---");

        foreach (var item in ScannedLogs)
        {
            sb.AppendLine($"[{item.TimeCreated:yyyy-MM-dd HH:mm:ss}] {item.Source}: {item.Message}");
        }

        return sb.ToString();
    }
}
