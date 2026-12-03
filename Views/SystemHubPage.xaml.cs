using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class SystemHubPage : Page
{
    public SystemHubPage()
    {
        InitializeComponent();
        DataContext = App.SystemHubVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.SystemHubVm.RefreshAllCommand.Execute(null);
}
