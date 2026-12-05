namespace PCMan.Models;

/// <summary>
/// Physical disk SMART &amp; NVMe/SSD health status.
/// </summary>
public sealed record DiskSmartHealthItem(
    string FriendlyName,
    string MediaType,
    string HealthStatus,
    string OperationalStatus);

/// <summary>
/// Signed hardware driver summary.
/// </summary>
public sealed record DriverAuditItem(
    string DeviceName,
    string DeviceClass,
    string DriverVersion,
    string DriverDateDisplay,
    bool IsAged);

/// <summary>
/// Installed Windows application from Registry Uninstall keys.
/// </summary>
public sealed record InstalledAppItem(
    string Name,
    string Publisher,
    string Version,
    double SizeMb,
    string UninstallCommand);

/// <summary>
/// Duplicate file or stale installer candidate discovered in Downloads.
/// </summary>
public sealed record DuplicateOrStaleFileItem(
    string FileName,
    string FullPath,
    double SizeMb,
    string Reason);
