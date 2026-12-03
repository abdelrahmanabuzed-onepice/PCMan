using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class GamesPage : Page
{
    private bool _initialized;

    public GamesPage()
    {
        InitializeComponent();
        DataContext = App.GamesVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        App.GamesVm.ScanGamesCommand.Execute(null);
    }
}
