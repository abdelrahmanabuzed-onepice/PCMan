using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class ProToolsPage : Page
{
    public ProToolsPage()
    {
        InitializeComponent();
        DataContext = App.ProToolsVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.ProToolsVm.RefreshCommand.Execute(null);
}
