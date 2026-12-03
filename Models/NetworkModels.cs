namespace PCMan.Models;

/// <summary>
/// Ping latency sample for a target host.
/// </summary>
public sealed record PingResultItem(
    string Host,
    long RoundtripMs,
    string Status);

/// <summary>
/// Active TCP listening port entry.
/// </summary>
public sealed record ListeningPortItem(
    int Port,
    string Scope);
