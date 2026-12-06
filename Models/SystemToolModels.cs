namespace PCMan.Models;

/// <summary>
/// Logical drive capacity snapshot.
/// </summary>
public sealed record DriveHealthItem(
    string Name,
    string VolumeLabel,
    double UsedGb,
    double TotalGb,
    double UsedPercent);

/// <summary>
/// Large file discovered on disk.
/// </summary>
public sealed record LargeFileItem(
    string FileName,
    string FullPath,
    double SizeMb);

/// <summary>
/// Laptop battery telemetry &amp; wear level.
/// </summary>
public sealed record BatteryHealthReport(
    bool HasBattery,
    int ChargePercent,
    string PowerSource,
    double DischargeWatts,
    double WearPercent,
    string EstimatedRuntime);

/// <summary>
/// Windows startup/autorun entry with persistence risk classification.
/// </summary>
public sealed record StartupEntryItem(
    string Name,
    string Command,
    string Location,
    bool IsEnabled,
    string RiskLevel = "Low",
    string RiskReason = "Standard startup item");
