namespace PCMan.Models;

/// <summary>
/// Represents a single hardware telemetry reading sampled from system sensors and universal Windows counters.
/// </summary>
public sealed record HardwareSnapshot(
    string CpuName,
    double CpuLoadPercent,
    double CpuTempCelsius,
    double CpuClockMhz,
    double CpuPowerWatts,
    double CpuFanRpm,
    string GpuName,
    double GpuLoadPercent,
    double GpuTempCelsius,
    double GpuVramUsedMb,
    double GpuVramTotalMb,
    double GpuSharedUsedMb,
    double GpuSharedTotalGb,
    double GpuFanRpm,
    double RamUsedGb,
    double RamTotalGb,
    double RamLoadPercent,
    double ChassisTempCelsius);
