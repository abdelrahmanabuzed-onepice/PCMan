using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class DashboardPage : Page
{
    public DashboardPage()
    {
        InitializeComponent();
        DataContext = App.DashboardVm;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.DashboardVm.StartPolling();

    private void OnUnloaded(object sender, RoutedEventArgs e) => App.DashboardVm.StopPolling();
}
