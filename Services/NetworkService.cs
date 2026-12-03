using System.Diagnostics;
using System.Net.NetworkInformation;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements network latency probing, DNS/Winsock repair, and local port inspection.
/// </summary>
public sealed class NetworkService : INetworkService
{
    private static readonly string[] ProbeHosts = ["1.1.1.1", "8.8.8.8", "github.com"];

    public async Task<IReadOnlyList<PingResultItem>> MeasureLatencyAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<PingResultItem>();
        foreach (string host in ProbeHosts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var ping = new Ping();
                PingReply reply = await ping.SendPingAsync(host, 2000);
                results.Add(new PingResultItem(
                    host,
                    reply.Status == IPStatus.Success ? reply.RoundtripTime : -1,
                    reply.Status.ToString()));
            }
            catch (Exception ex)
            {
                results.Add(new PingResultItem(host, -1, ex.Message));
            }
        }

        return results;
    }

    public Task<string> FlushDnsAsync(CancellationToken cancellationToken = default)
        => RunNetCmdAsync("ipconfig.exe", "/flushdns", cancellationToken);

    public Task<string> ResetWinsockAsync(CancellationToken cancellationToken = default)
        => RunNetCmdAsync("netsh.exe", "winsock reset", cancellationToken);

    public IReadOnlyList<ListeningPortItem> GetListeningPorts(int maxCount = 25)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Select(ep => new ListeningPortItem(ep.Port, ep.Address.IsIPv6LinkLocal || ep.Address.ToString().StartsWith("127.") ? "Loopback" : "Any/LAN"))
                .DistinctBy(p => p.Port)
                .OrderBy(p => p.Port)
                .Take(maxCount)
                .ToList();
        }
        catch
        {
            return Array.Empty<ListeningPortItem>();
        }
    }

    public string GetActiveAdapterSummary()
    {
        try
        {
            NetworkInterface? up = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n =>
                    n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);

            if (up is null)
            {
                return "No active physical adapter";
            }

            double mbps = up.Speed > 0 ? Math.Round(up.Speed / 1_000_000.0, 0) : 0;
            return $"{up.Name} ({up.NetworkInterfaceType}) • {mbps} Mbps";
        }
        catch
        {
            return "Adapter status unavailable";
        }
    }

    private static async Task<string> RunNetCmdAsync(string exe, string args, CancellationToken ct)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            string output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return string.IsNullOrWhiteSpace(output) ? $"{exe} {args} completed." : output.Trim();
        }
        catch (Exception ex)
        {
            return $"Command failed: {ex.Message}";
        }
    }
}
