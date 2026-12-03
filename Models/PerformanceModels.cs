namespace PCMan.Models;

/// <summary>
/// Represents a Windows power plan.
/// </summary>
public sealed record PowerPlanInfo(
    string Guid,
    string Name,
    bool IsActive);

/// <summary>
/// Represents a running user-space process for performance monitoring.
/// </summary>
public sealed record ProcessInfoItem(
    int Pid,
    string Name,
    double MemoryMb);

/// <summary>
/// Summary of a Smart Optimize pass (Thermal Cap, RAM Flush, Task Kill, Cache Clean).
/// </summary>
public sealed record OptimizationReport(
    bool ThermalCapApplied,
    int MaxCpuPercent,
    double RamFreedMb,
    int ProcessesKilled,
    double CacheFreedMb,
    int TempFilesDeleted,
    string SummaryText);
