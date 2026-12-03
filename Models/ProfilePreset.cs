namespace PCMan.Models;

/// <summary>
/// Saved optimization profile preset.
/// </summary>
public sealed record ProfilePreset(
    string Name,
    int MinCpuPercent,
    int MaxCpuPercent,
    bool PassiveCooling,
    bool AutoRamWatchdog);
