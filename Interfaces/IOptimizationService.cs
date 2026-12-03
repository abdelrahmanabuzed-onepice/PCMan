using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Performs enterprise-style thermal throttling, RAM flushing, background app cleanup, and cache cleaning.
/// </summary>
public interface IOptimizationService
{
    Task<bool> SetMaxCpuStateAsync(int maxPercent, CancellationToken cancellationToken = default);
    Task<bool> SetGamingStabilityModeAsync(bool enable, CancellationToken cancellationToken = default);
    Task<bool> SetSilentCoolModeAsync(CancellationToken cancellationToken = default);
    Task<bool> SetActiveCoolDownModeAsync(CancellationToken cancellationToken = default);
    Task<(bool Success, string Message)> TrySetBiosFanAlwaysOnAsync(bool enable, CancellationToken cancellationToken = default);
    Task<double> FlushRamAsync(CancellationToken cancellationToken = default);
    Task<int> KillNonWindowsBloatAsync(bool includeAiAndHeavyApps = false, CancellationToken cancellationToken = default);
    Task<(double FreedMb, int FilesDeleted)> ClearTempCachesAsync(CancellationToken cancellationToken = default);
    Task<OptimizationReport> RunSmartOptimizeAsync(int maxCpuPercent = 85, CancellationToken cancellationToken = default);
}
