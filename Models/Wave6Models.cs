namespace PCMan.Models;

/// <summary>
/// Result of checking GitHub Releases for a newer PCMan version.
/// </summary>
public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string Message);

/// <summary>
/// Before-vs-after hardware optimization delta snapshot.
/// </summary>
public sealed record OptimizationDiffSummary(
    double RamBeforeGb,
    double RamAfterGb,
    double TempBeforeC,
    double TempAfterC,
    string FormattedSummary);
