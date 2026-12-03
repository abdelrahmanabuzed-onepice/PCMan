using System.Windows;
using PCMan.ViewModels;
using PCMan.Views;
using Wpf.Ui.Controls;

namespace PCMan;

/// <summary>
/// Main application window hosting the WPF-UI navigation shell.
/// </summary>
public partial class MainWindow : FluentWindow
{
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RootNavigation.Navigate(typeof(DashboardPage));
    }
}
