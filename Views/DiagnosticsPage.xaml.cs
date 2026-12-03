using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class DiagnosticsPage : Page
{
    public DiagnosticsPage()
    {
        InitializeComponent();
        DataContext = App.DiagnosticsVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.DiagnosticsVm.LoadEventsCommand.Execute(null);
}
