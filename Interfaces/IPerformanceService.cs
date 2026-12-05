using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Manages Windows power plans and background process optimization.
/// </summary>
public interface IPerformanceService
{
    Task<IReadOnlyList<PowerPlanInfo>> GetPowerPlansAsync(CancellationToken cancellationToken = default);
    Task<bool> SetActivePowerPlanAsync(string guid, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProcessInfoItem>> GetTopMemoryProcessesAsync(int maxCount = 20, CancellationToken cancellationToken = default);
    bool TryTerminateProcess(int pid, out string message);
    bool TrySetProcessPriority(int pid, System.Diagnostics.ProcessPriorityClass priority, out string message);
    bool TryTrimProcessMemory(int pid, out string message);
    bool TryOpenProcessLocation(int pid, out string message);
    bool TrySetAffinityLeaveTwoCores(int pid, out string message) { message = "Not supported."; return false; }
}
