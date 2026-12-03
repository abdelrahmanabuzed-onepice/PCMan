namespace PCMan.Models;

/// <summary>
/// Non-critical Windows service entry.
/// </summary>
public sealed record WindowsServiceItem(
    string ServiceName,
    string DisplayName,
    string Status);
