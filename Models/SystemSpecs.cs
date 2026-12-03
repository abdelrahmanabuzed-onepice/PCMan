namespace PCMan.Models;

/// <summary>
/// Represents a physical storage drive from WMI.
/// </summary>
public sealed record StorageDriveSpec(
    string Model,
    string InterfaceType,
    string SizeDisplay);

/// <summary>
/// Represents a physical network adapter from WMI (excluding public IP details).
/// </summary>
public sealed record NetworkAdapterSpec(
    string Name,
    string MacAddress,
    string SpeedDisplay);

/// <summary>
/// Aggregated IT hardware & OS specifications.
/// </summary>
public sealed record SystemSpecs(
    string OsName,
    string OsVersion,
    string Architecture,
    string MotherboardManufacturer,
    string MotherboardProduct,
    string BiosVersion,
    string CpuName,
    string CpuCoresThreads,
    string RamSummary,
    string GpuSummary,
    IReadOnlyList<StorageDriveSpec> StorageDrives,
    IReadOnlyList<NetworkAdapterSpec> NetworkAdapters);
