using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class ItSpecsPage : Page
{
    private bool _initialized;

    public ItSpecsPage()
    {
        InitializeComponent();
        DataContext = App.ItSpecsVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        App.ItSpecsVm.LoadSpecsCommand.Execute(null);
    }
}
