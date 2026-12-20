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

    /// <summary>
    /// Applies explicit processor minimum/maximum bounds and cooling policy, capturing the user's
    /// pre-existing power plan settings so <see cref="RestoreCpuCapAsync"/> restores them cleanly.
    /// </summary>
    Task<bool> SetProcessorStateRangeAsync(
        int minPercent,
        int maxPercent,
        bool activeCooling,
        CancellationToken cancellationToken = default)
        => SetGamingStabilityModeAsync(minPercent >= 80, cancellationToken);

    /// <summary>
    /// Writes back the AC/DC Maximum Processor State values captured before the first cap was applied.
    /// Called when a thermal guard releases, when the guard is disabled, and on application exit so a
    /// CPU cap applied by PCMan never outlives the process that applied it.
    /// </summary>
    Task<bool> RestoreCpuCapAsync(CancellationToken cancellationToken = default);
    Task<(bool Success, string Message)> TrySetBiosFanAlwaysOnAsync(bool enable, CancellationToken cancellationToken = default);
    Task<double> FlushRamAsync(CancellationToken cancellationToken = default);
    Task<int> KillNonWindowsBloatAsync(bool includeAiAndHeavyApps = false, CancellationToken cancellationToken = default);
    Task<(double FreedMb, int FilesDeleted)> ClearTempCachesAsync(CancellationToken cancellationToken = default);
    Task<OptimizationReport> RunSmartOptimizeAsync(int maxCpuPercent = 85, CancellationToken cancellationToken = default);
}
