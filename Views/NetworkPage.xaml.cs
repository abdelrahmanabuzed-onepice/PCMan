using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class NetworkPage : Page
{
    public NetworkPage()
    {
        InitializeComponent();
        DataContext = App.NetworkVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.NetworkVm.RefreshCommand.Execute(null);
}
