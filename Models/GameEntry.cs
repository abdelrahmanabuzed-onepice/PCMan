namespace PCMan.Models;

/// <summary>
/// Represents a discovered or user-added PC game.
/// </summary>
public sealed record GameEntry(
    string Title,
    string Platform,
    string InstallPath,
    string? LaunchTarget,
    bool IsBoostEnabled = true);
