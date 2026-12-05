using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Provides live ping diagnostics, DNS/Winsock tools, and listening port inspection.
/// </summary>
public interface INetworkService
{
    Task<IReadOnlyList<PingResultItem>> MeasureLatencyAsync(CancellationToken cancellationToken = default);
    Task<string> FlushDnsAsync(CancellationToken cancellationToken = default);
    Task<string> ResetWinsockAsync(CancellationToken cancellationToken = default);
    IReadOnlyList<ListeningPortItem> GetListeningPorts(int maxCount = 25);
    string GetActiveAdapterSummary();
    Task<IReadOnlyList<DnsBenchmarkItem>> RunDnsBenchmarkAsync(CancellationToken cancellationToken = default);
    Task<string> ApplyDnsPresetAsync(string? primaryIp, string? secondaryIp, CancellationToken cancellationToken = default);
    NetworkSpeedSample SampleBandwidth();
}
