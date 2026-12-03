using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.ViewModels;

/// <summary>
/// View model for the Network &amp; Ping Guard page.
/// </summary>
public partial class NetworkViewModel : ObservableObject
{
    private readonly INetworkService _networkService;

    [ObservableProperty] private string _adapterSummary = "Detecting network adapter...";
    [ObservableProperty] private string _statusMessage = "Ready.";
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<PingResultItem> PingResults { get; } = new();
    public ObservableCollection<ListeningPortItem> ListeningPorts { get; } = new();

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

            StatusMessage = $"Updated at {DateTime.Now:HH:mm:ss}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task FlushDnsAsync()
    {
        StatusMessage = await _networkService.FlushDnsAsync();
    }

    [RelayCommand]
    private async Task ResetWinsockAsync()
    {
        StatusMessage = await _networkService.ResetWinsockAsync();
    }
}
