using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// View model for System Diagnostics &amp; Repair (v1.11.0) and Benchmark Lab (v1.13.0).
/// </summary>
public partial class DiagnosticsViewModel : ObservableObject
{
    private readonly IDiagnosticsService _diagService;
    private readonly IBenchmarkService _benchService;
    private readonly ISystemSpecsService _specsService;
    private readonly IHardwareMonitorService _hardwareService;

    [ObservableProperty] private string _statusMessage = "Diagnostics & Benchmark Lab ready.";
    [ObservableProperty] private string _benchmarkSummary = "Run the built-in benchmark to measure frame-pacing & memory speed.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<SystemEventItem> RecentErrors { get; } = new();

    public DiagnosticsViewModel(
        IDiagnosticsService diagService,
        IBenchmarkService benchService,
        ISystemSpecsService specsService,
        IHardwareMonitorService hardwareService)
    {
        _diagService = diagService;
        _benchService = benchService;
        _specsService = specsService;
        _hardwareService = hardwareService;
    }

    [RelayCommand]
    private async Task LoadEventsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var events = await _diagService.GetRecentSystemErrorsAsync(10);
            RecentErrors.Clear();
            foreach (var e in events)
            {
                RecentErrors.Add(e);
            }

            StatusMessage = $"Loaded {RecentErrors.Count} recent System error event(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RunSfc()
    {
        _diagService.LaunchElevatedCommand("sfc /scannow");
        StatusMessage = "Launched elevated SFC /SCANNOW scan.";
    }

    [RelayCommand]
    private void RunDism()
    {
        _diagService.LaunchElevatedCommand("DISM /Online /Cleanup-Image /RestoreHealth");
        StatusMessage = "Launched elevated DISM RestoreHealth.";
    }

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
        HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
        string path = await _diagService.ExportHealthReportAsync(specs, snap);
        StatusMessage = $"Exported report to: {path}";
    }

    [RelayCommand]
    private async Task ExportMarkdownBundleAsync()
    {
        SystemSpecs specs = await _specsService.GetSystemSpecsAsync();
        HardwareSnapshot snap = await Task.Run(() => _hardwareService.GetSnapshot());
        var errors = await _diagService.GetRecentSystemErrorsAsync(15);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        string path = System.IO.Path.Combine(desktop, $"PCMan_FullAudit_{DateTime.Now:yyyyMMdd_HHmmss}.md");

        string markdown = BuildMarkdownAuditBundle(specs, snap, errors, DateTime.Now);
        string safePath = await Task.Run(
            () => DiagnosticLogHelper.WriteAtomicUtf8Text(path, markdown, System.Text.Encoding.UTF8));
        StatusMessage = $"Exported Markdown Audit Bundle: {safePath}";
    }

    public static string BuildMarkdownAuditBundle(
        SystemSpecs specs,
        HardwareSnapshot snap,
        IReadOnlyList<SystemEventItem> errors,
        DateTime generatedAt)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# PCMan Cryo Pro — Full Diagnostic Audit");
        sb.AppendLine($"- **Generated**: {generatedAt:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **OS**: {DiagnosticLogHelper.SanitizeLogText(specs.OsName)} ({DiagnosticLogHelper.SanitizeLogText(specs.OsVersion)}, {DiagnosticLogHelper.SanitizeLogText(specs.Architecture)})");
        sb.AppendLine($"- **Motherboard**: {DiagnosticLogHelper.SanitizeLogText(specs.MotherboardManufacturer)} {DiagnosticLogHelper.SanitizeLogText(specs.MotherboardProduct)} | BIOS `{DiagnosticLogHelper.SanitizeLogText(specs.BiosVersion)}`");
        sb.AppendLine($"- **CPU**: {DiagnosticLogHelper.SanitizeLogText(snap.CpuName)} (`{snap.CpuLoadPercent}%`, `{snap.CpuTempCelsius}°C`, `{snap.CpuClockMhz} MHz`)");
        sb.AppendLine($"- **GPU**: {DiagnosticLogHelper.SanitizeLogText(snap.GpuName)} (`{snap.GpuLoadPercent}%`, VRAM `{snap.GpuVramUsedMb}/{snap.GpuVramTotalMb} MB`)");
        sb.AppendLine($"- **RAM**: `{snap.RamUsedGb}/{snap.RamTotalGb} GB` (`{snap.RamLoadPercent}%`)");
        sb.AppendLine();
        sb.AppendLine("## Recent Windows System Errors");
        if (errors.Count == 0)
        {
            sb.AppendLine("- None detected.");
        }
        else
        {
            foreach (var e in errors)
            {
                string safeSource = DiagnosticLogHelper.SanitizeLogText(e.Source);
                string safeMessage = DiagnosticLogHelper.SanitizeLogText(e.Message);
                sb.AppendLine($"- `[{e.TimeCreated:yyyy-MM-dd HH:mm:ss}]` **{safeSource}**: {safeMessage}");
            }
        }

        return sb.ToString();
    }

    [RelayCommand]
    private async Task RunBenchmarkAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BenchmarkSummary = "Running 180-frame CPU pacing + 128 MB RAM bandwidth test...";
        try
        {
            BenchmarkResult res = await _benchService.RunBenchmarkAsync();
            BenchmarkSummary =
                $"Score: {res.Score} | Avg: {res.AvgFrameMs}ms | P95: {res.P95FrameMs}ms | Spike: {res.MaxSpikeMs}ms | " +
                $"RAM: {res.RamSpeedMbPerSec} MB/s | Temp: {res.TempBeforeC}C -> {res.TempAfterC}C";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
