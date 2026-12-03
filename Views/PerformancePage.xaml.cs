using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class PerformancePage : Page
{
    public PerformancePage()
    {
        InitializeComponent();
        DataContext = App.PerformanceVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.PerformanceVm.RefreshAllCommand.Execute(null);
}
