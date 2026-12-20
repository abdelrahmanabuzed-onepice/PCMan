using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Implements network latency probing, DNS/Winsock repair, and local port inspection.
/// </summary>
public sealed class NetworkService : INetworkService
{
    private static readonly string[] ProbeHosts = ["1.1.1.1", "8.8.8.8", "github.com"];
    private static readonly (string Name, string Primary, string Secondary)[] DnsProviders =
    [
        ("Cloudflare", "1.1.1.1", "1.0.0.1"),
        ("Google Public DNS", "8.8.8.8", "8.8.4.4"),
        ("Quad9 Security", "9.9.9.9", "149.112.112.112"),
        ("OpenDNS", "208.67.222.222", "208.67.220.220")
    ];

    private long _prevRxBytes;
    private long _prevTxBytes;
    private DateTime _prevSampleTime = DateTime.MinValue;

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
                results.Add(new PingResultItem(host, -1, PCMan.Helpers.DiagnosticLogHelper.SanitizeLogText(ex.Message)));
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
                .Select(ep => new ListeningPortItem(ep.Port, ClassifyListeningScope(ep.Address)))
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

    internal static string ClassifyListeningScope(IPAddress address)
        => IPAddress.IsLoopback(address) ? "Loopback"
            : address.IsIPv6LinkLocal ? "Link-Local"
            : "Any/LAN";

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

    public async Task<IReadOnlyList<DnsBenchmarkItem>> RunDnsBenchmarkAsync(CancellationToken cancellationToken = default)
    {
        var tasks = DnsProviders.Select(async provider =>
        {
            var rtts = new List<long>();
            for (int i = 0; i < 3; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var ping = new Ping();
                    PingReply reply = await ping.SendPingAsync(provider.Primary, 1500);
                    if (reply.Status == IPStatus.Success)
                    {
                        rtts.Add(reply.RoundtripTime);
                    }
                }
                catch
                {
                    // Timeout or unreachable.
                }
            }

            bool ok = rtts.Count > 0;
            double avg = ok ? Math.Round(rtts.Average(), 1) : 9999;
            return new DnsBenchmarkItem(provider.Name, provider.Primary, provider.Secondary, avg, ok);
        });

        DnsBenchmarkItem[] results = await Task.WhenAll(tasks);
        return results.OrderBy(r => r.AvgLatencyMs).ToList();
    }

    public async Task<string> ApplyDnsPresetAsync(string? primaryIp, string? secondaryIp, CancellationToken cancellationToken = default)
    {
        NetworkInterface? up = GetActivePhysicalAdapter();
        if (up is null)
        {
            return "No active network adapter found.";
        }

        string safeName = SanitizeInterfaceName(up.Name);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            return "Active network adapter has an invalid interface name.";
        }

        if (string.IsNullOrWhiteSpace(primaryIp))
        {
            (_, string dhcpMsg) = await RunNetCmdArgsCoreAsync("netsh.exe", cancellationToken, "interface", "ipv4", "set", "dns", $"name={safeName}", "source=dhcp");
            return dhcpMsg;
        }

        if (!IPAddress.TryParse(primaryIp.Trim(), out IPAddress? pIp) || pIp.AddressFamily != AddressFamily.InterNetwork)
        {
            return "Invalid primary IPv4 DNS address.";
        }

        string cleanPrimary = pIp.ToString();
        (bool primaryOk, string r1) = await RunNetCmdArgsCoreAsync("netsh.exe", cancellationToken, "interface", "ipv4", "set", "dns", $"name={safeName}", "static", cleanPrimary, "primary");
        if (!primaryOk)
        {
            return r1;
        }

        string? secondaryWarning = null;
        if (!string.IsNullOrWhiteSpace(secondaryIp) &&
            IPAddress.TryParse(secondaryIp.Trim(), out IPAddress? sIp) &&
            sIp.AddressFamily == AddressFamily.InterNetwork)
        {
            (bool secOk, string r2) = await RunNetCmdArgsCoreAsync("netsh.exe", cancellationToken, "interface", "ipv4", "add", "dns", $"name={safeName}", sIp.ToString(), "index=2");
            if (!secOk)
            {
                secondaryWarning = r2;
            }
        }

        return secondaryWarning is null
            ? $"Applied DNS {cleanPrimary} on '{safeName}'. {r1}".Trim()
            : $"Applied primary DNS {cleanPrimary} on '{safeName}', but secondary failed: {secondaryWarning}".Trim();
    }

    public NetworkSpeedSample SampleBandwidth()
    {
        try
        {
            NetworkInterface? up = GetActivePhysicalAdapter();
            if (up is null)
            {
                return new NetworkSpeedSample(0, 0, "DL: 0.0 Mbps  •  UL: 0.0 Mbps");
            }

            IPv4InterfaceStatistics stats = up.GetIPv4Statistics();
            DateTime now = DateTime.UtcNow;
            long rx = stats.BytesReceived;
            long tx = stats.BytesSent;

            if (_prevSampleTime == DateTime.MinValue)
            {
                _prevRxBytes = rx;
                _prevTxBytes = tx;
                _prevSampleTime = now;
                return new NetworkSpeedSample(0, 0, "DL: 0.0 Mbps  •  UL: 0.0 Mbps");
            }

            double secs = Math.Max(0.2, (now - _prevSampleTime).TotalSeconds);
            double dlMbps = Math.Max(0, ((rx - _prevRxBytes) * 8.0) / (secs * 1_000_000.0));
            double ulMbps = Math.Max(0, ((tx - _prevTxBytes) * 8.0) / (secs * 1_000_000.0));
            _prevRxBytes = rx;
            _prevTxBytes = tx;
            _prevSampleTime = now;

            dlMbps = Math.Round(dlMbps, 2);
            ulMbps = Math.Round(ulMbps, 2);
            return new NetworkSpeedSample(dlMbps, ulMbps, $"DL: {dlMbps:0.00} Mbps  •  UL: {ulMbps:0.00} Mbps");
        }
        catch
        {
            return new NetworkSpeedSample(0, 0, "DL: --  •  UL: --");
        }
    }

    private static NetworkInterface? GetActivePhysicalAdapter()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);
    }

    public static string SanitizeInterfaceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var chars = name
            .Where(c => !char.IsControl(c) && c is not ('"' or '\'' or '&' or '|' or ';' or '<' or '>' or '%' or '\\'))
            .ToArray();
        return new string(chars).Trim();
    }

    private static string ResolveSystemBinary(string exe)
    {
        string sysDir = Environment.SystemDirectory;
        return string.IsNullOrWhiteSpace(sysDir) ? exe : Path.Combine(sysDir, exe);
    }

    private static async Task<(bool Success, string Message)> RunNetCmdArgsCoreAsync(string exe, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveSystemBinary(exe),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        (int exitCode, string stdOut, string stdErr) = await OptimizationService.ExecuteProcessWithTimeoutAsync(psi, ct, timeoutSeconds: 15);
        string detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim()
            : !string.IsNullOrWhiteSpace(stdOut) ? stdOut.Trim()
            : $"exit code {exitCode}";

        if (exitCode == 0)
        {
            string okText = string.IsNullOrWhiteSpace(stdOut)
                ? $"{exe} {string.Join(' ', args)} completed."
                : DiagnosticLogHelper.SanitizeLogText(stdOut.Trim());
            return (true, okText);
        }

        return (false, DiagnosticLogHelper.SanitizeLogText($"{exe} failed ({detail})."));
    }

    private static async Task<string> RunNetCmdAsync(string exe, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ResolveSystemBinary(exe),
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        (int exitCode, string stdOut, string stdErr) = await OptimizationService.ExecuteProcessWithTimeoutAsync(psi, ct, timeoutSeconds: 15);
        if (exitCode == 0)
        {
            return string.IsNullOrWhiteSpace(stdOut)
                ? $"{exe} {args} completed."
                : DiagnosticLogHelper.SanitizeLogText(stdOut.Trim());
        }

        string detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim()
            : !string.IsNullOrWhiteSpace(stdOut) ? stdOut.Trim()
            : $"exit code {exitCode}";
        return DiagnosticLogHelper.SanitizeLogText($"{exe} failed ({detail}).");
    }
}
