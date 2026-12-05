using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace PCMan.Views;

public partial class DashboardPage : Page
{
    private Storyboard? _fanStoryboard;

    public DashboardPage()
    {
        InitializeComponent();
        DataContext = App.DashboardVm;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _fanStoryboard = TryFindResource("FanSpinStoryboard") as Storyboard;
        _fanStoryboard?.Begin(this, isControllable: true);
        _fanStoryboard?.SetSpeedRatio(this, App.DashboardVm.FanSpeedRatio);

        App.DashboardVm.PropertyChanged += OnDashboardVmPropertyChanged;
        App.DashboardVm.StartPolling();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.DashboardVm.PropertyChanged -= OnDashboardVmPropertyChanged;
        _fanStoryboard?.Stop(this);
        App.DashboardVm.StopPolling();
    }

    private void OnDashboardVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModels.DashboardViewModel.FanSpeedRatio) && _fanStoryboard is not null)
        {
            Dispatcher.InvokeAsync(() => _fanStoryboard.SetSpeedRatio(this, App.DashboardVm.FanSpeedRatio));
        }
    }
}
