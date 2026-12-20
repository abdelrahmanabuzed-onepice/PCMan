using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// Manages Windows power plans, thermal CPU throttling, RAM flushing, cache cleaning, and background processes.
/// </summary>
public partial class PerformanceViewModel : ObservableObject
{
    private readonly IPerformanceService _performanceService;
    private readonly IOptimizationService _optimizationService;
    private List<ProcessInfoItem> _allProcesses = new();

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _cpuMaxCapPercent = 85;
    [ObservableProperty] private bool _includeAiAndHeavyApps;
    [ObservableProperty] private string _processSearchQuery = string.Empty;
    [ObservableProperty] private string _statusMessage = "Ready to optimize.";

    public ObservableCollection<PowerPlanInfo> PowerPlans { get; } = new();
    public ObservableCollection<ProcessInfoItem> TopProcesses { get; } = new();

    public PerformanceViewModel(IPerformanceService performanceService, IOptimizationService optimizationService)
    {
        _performanceService = performanceService;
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
            await RefreshAllCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAllCoreAsync()
    {
        var plansTask = _performanceService.GetPowerPlansAsync();
        var procsTask = _performanceService.GetTopMemoryProcessesAsync(20);
        await Task.WhenAll(plansTask, procsTask);

        PowerPlans.Clear();
        foreach (var plan in plansTask.Result)
        {
            PowerPlans.Add(plan);
        }

        _allProcesses = procsTask.Result.ToList();
        ApplyProcessFilter();

        StatusMessage = $"Loaded {PowerPlans.Count} power plan(s) and top {TopProcesses.Count} processes.";
    }

    partial void OnProcessSearchQueryChanged(string value) => ApplyProcessFilter();

    private void ApplyProcessFilter()
    {
        TopProcesses.Clear();
        IEnumerable<ProcessInfoItem> items = string.IsNullOrWhiteSpace(ProcessSearchQuery)
            ? _allProcesses
            : _allProcesses.Where(p => p.Name.Contains(ProcessSearchQuery, StringComparison.OrdinalIgnoreCase));
        foreach (var proc in items)
        {
            TopProcesses.Add(proc);
        }
    }

    [RelayCommand]
    private void LimitProcessAffinity(ProcessInfoItem? proc)
    {
        if (proc is null) return;
        _performanceService.TrySetAffinityLeaveTwoCores(proc.Pid, out string msg);
        StatusMessage = msg;
    }

    [RelayCommand]
    private async Task ApplyCpuCapAsync()
    {
        bool ok = await _optimizationService.SetMaxCpuStateAsync(CpuMaxCapPercent);
        StatusMessage = ok
            ? $"Enforced Max CPU State = {CpuMaxCapPercent}% (reduces heat & power draw)."
            : "Failed to update Max CPU State via powercfg.";
    }

    [RelayCommand]
    private async Task EnableGamingStabilityAsync()
    {
        bool ok = await _optimizationService.SetGamingStabilityModeAsync(enable: true);
        if (ok)
        {
            CpuMaxCapPercent = 100;
        }
        StatusMessage = ok
            ? "Gaming Stability Mode ON: Min CPU 85%, Max 100%, Core Parking 100% (No clock dips)."
            : "Failed to enable Gaming Stability Mode.";
    }

    [RelayCommand]
    private async Task EnableSilentCoolAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            bool ok = await _optimizationService.SetSilentCoolModeAsync();
            if (ok)
            {
                CpuMaxCapPercent = 85;
                double freedMb = await _optimizationService.FlushRamAsync();
                await RefreshAllCoreAsync();
                StatusMessage = $"Silent Cool AI Mode ON (Max 85%, Passive Cooling) + Freed {freedMb:0.0} MB RAM.";
            }
            else
            {
                StatusMessage = "Failed to enable Silent Cool Mode.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task EnableActiveCoolDownAsync()
    {
        bool ok = await _optimizationService.SetActiveCoolDownModeAsync();
        if (ok)
        {
            CpuMaxCapPercent = 70;
        }
        StatusMessage = ok
            ? "Active Cool-Down ON: ACPI Active Cooling (early fan spin) + CPU capped at 70%."
            : "Failed to enable Active Cool-Down.";
    }

    [RelayCommand]
    private async Task EnableBiosFanAlwaysOnAsync()
    {
        var (_, msg) = await _optimizationService.TrySetBiosFanAlwaysOnAsync(true);
        StatusMessage = msg;
    }

    [RelayCommand]
    private async Task FlushRamAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            double freedMb = await _optimizationService.FlushRamAsync();
            await RefreshAllCoreAsync();
            StatusMessage = $"Flushed working sets — freed {freedMb:0.0} MB RAM.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CleanTempCacheAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var (freedMb, count) = await _optimizationService.ClearTempCachesAsync();
            StatusMessage = $"Cleared {count} temp/cache files ({freedMb:0.0} MB freed).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task KillNonWindowsBloatAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            int killed = await _optimizationService.KillNonWindowsBloatAsync(IncludeAiAndHeavyApps);
            await RefreshAllCoreAsync();
            StatusMessage = $"Closed {killed} non-Windows background app(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ActivatePowerPlanAsync(PowerPlanInfo? plan)
    {
        if (plan is null)
        {
            return;
        }

        bool ok = await _performanceService.SetActivePowerPlanAsync(plan.Guid);
        StatusMessage = ok
            ? $"Activated power plan: {plan.Name}"
            : $"Failed to switch to {plan.Name}";
        await RefreshAllAsync();
    }

    [RelayCommand]
    private async Task EndProcessAsync(ProcessInfoItem? proc)
    {
        if (proc is null)
        {
            return;
        }

        _performanceService.TryTerminateProcess(proc.Pid, out string msg);
        StatusMessage = msg;
        await RefreshAllAsync();
    }

    [RelayCommand]
    private void BoostProcessPriority(ProcessInfoItem? proc)
    {
        if (proc is null)
        {
            return;
        }

        _performanceService.TrySetProcessPriority(proc.Pid, System.Diagnostics.ProcessPriorityClass.High, out string msg);
        StatusMessage = msg;
    }

    [RelayCommand]
    private async Task TrimProcessRamAsync(ProcessInfoItem? proc)
    {
        if (proc is null)
        {
            return;
        }

        _performanceService.TryTrimProcessMemory(proc.Pid, out string msg);
        StatusMessage = msg;
        await RefreshAllAsync();
    }

    [RelayCommand]
    private void OpenProcessFolder(ProcessInfoItem? proc)
    {
        if (proc is null)
        {
            return;
        }

        _performanceService.TryOpenProcessLocation(proc.Pid, out string msg);
        StatusMessage = msg;
    }
}
