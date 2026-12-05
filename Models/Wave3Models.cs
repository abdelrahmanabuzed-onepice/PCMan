namespace PCMan.Models;

/// <summary>
/// Snapshot of Windows gaming latency &amp; registry optimizations.
/// </summary>
public sealed record GamingTweaksState(
    bool GameDvrDisabled,
    bool RawMouseInputEnabled,
    bool NetworkThrottlingDisabled,
    string HagsStatus);

/// <summary>
/// Single Windows security posture check item.
/// </summary>
public sealed record SecurityCheckItem(
    string Name,
    string Status,
    bool IsHealthy);

/// <summary>
/// Aggregated Windows defensive security audit report.
/// </summary>
public sealed record SecurityAuditReport(
    int SecurityScore,
    string Summary,
    IReadOnlyList<SecurityCheckItem> Checks);

/// <summary>
/// DNS benchmark candidate result.
/// </summary>
public sealed record DnsBenchmarkItem(
    string ProviderName,
    string PrimaryIp,
    string SecondaryIp,
    double AvgLatencyMs,
    bool Reachable);

/// <summary>
/// Real-time network adapter throughput sample.
/// </summary>
public sealed record NetworkSpeedSample(
    double DownloadMbps,
    double UploadMbps,
    string DisplayText);

/// <summary>
/// Per-application safe cache cleanup summary.
/// </summary>
public sealed record AppCacheCleanItem(
    string AppName,
    int FilesDeleted,
    double FreedMb);
