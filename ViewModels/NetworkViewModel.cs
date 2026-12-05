using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// View model for Network &amp; Ping Guard, DNS Benchmark, and Live Bandwidth Speedometer.
/// </summary>
public partial class NetworkViewModel : ObservableObject
{
    private readonly INetworkService _networkService;

    [ObservableProperty] private string _adapterSummary = "Detecting network adapter...";
    [ObservableProperty] private string _bandwidthDisplay = "DL: 0.00 Mbps  •  UL: 0.00 Mbps";
    [ObservableProperty] private string _statusMessage = "Ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<PingResultItem> PingResults { get; } = new();
    public ObservableCollection<ListeningPortItem> ListeningPorts { get; } = new();
    public ObservableCollection<DnsBenchmarkItem> DnsBenchmarks { get; } = new();

    public NetworkViewModel(INetworkService networkService)
    {
        _networkService = networkService;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            AdapterSummary = _networkService.GetActiveAdapterSummary();
            BandwidthDisplay = _networkService.SampleBandwidth().DisplayText;

            var pings = await _networkService.MeasureLatencyAsync();
            PingResults.Clear();
            foreach (var p in pings)
            {
                PingResults.Add(p);
            }

            ListeningPorts.Clear();
            foreach (var port in _networkService.GetListeningPorts())
            {
                ListeningPorts.Add(port);
            }

            BandwidthDisplay = _networkService.SampleBandwidth().DisplayText;
            StatusMessage = $"Updated at {DateTime.Now:HH:mm:ss}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RunDnsBenchmarkAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Benchmarking Cloudflare, Google, Quad9, OpenDNS (3 pings each)...";
        try
        {
            var results = await _networkService.RunDnsBenchmarkAsync();
            DnsBenchmarks.Clear();
            foreach (var item in results)
            {
                DnsBenchmarks.Add(item);
            }

            DnsBenchmarkItem? fastest = results.FirstOrDefault(r => r.Reachable);
            StatusMessage = fastest is not null
                ? $"Fastest DNS: {fastest.ProviderName} ({fastest.PrimaryIp}) at {fastest.AvgLatencyMs} ms."
                : "No DNS servers responded to ICMP ping.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyDnsAsync(DnsBenchmarkItem? item)
    {
        if (item is null) return;
        StatusMessage = await _networkService.ApplyDnsPresetAsync(item.PrimaryIp, item.SecondaryIp);
    }

    [RelayCommand]
    private async Task ResetDnsDhcpAsync()
    {
        StatusMessage = await _networkService.ApplyDnsPresetAsync(null, null);
    }

    [RelayCommand]
    private async Task FlushDnsAsync() => StatusMessage = await _networkService.FlushDnsAsync();

    [RelayCommand]
    private async Task ResetWinsockAsync() => StatusMessage = await _networkService.ResetWinsockAsync();
}
