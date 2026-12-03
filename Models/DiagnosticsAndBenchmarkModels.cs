namespace PCMan.Models;

/// <summary>
/// Windows Event Log critical/error entry.
/// </summary>
public sealed record SystemEventItem(
    DateTime TimeCreated,
    string Source,
    string Message);

/// <summary>
/// Built-in CPU &amp; Frame-Pacing benchmark result.
/// </summary>
public sealed record BenchmarkResult(
    double AvgFrameMs,
    double P95FrameMs,
    double MaxSpikeMs,
    double RamSpeedMbPerSec,
    double TempBeforeC,
    double TempAfterC,
    int Score);
