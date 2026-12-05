using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Inspects Disk SMART/NVMe health, hardware drivers, installed apps, and duplicate/stale downloads.
/// </summary>
public interface ISystemInspectorService
{
    Task<IReadOnlyList<DiskSmartHealthItem>> GetDiskSmartHealthAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DriverAuditItem>> GetKeyDriversAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default);
    bool TryLaunchUninstaller(InstalledAppItem app, out string message);
    Task<IReadOnlyList<DuplicateOrStaleFileItem>> ScanDownloadsCleanupAsync(CancellationToken cancellationToken = default);
    bool TryDeleteFile(string fullPath, out string message);
}
