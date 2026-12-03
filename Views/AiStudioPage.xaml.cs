using System.Windows;
using System.Windows.Controls;

namespace PCMan.Views;

public partial class AiStudioPage : Page
{
    public AiStudioPage()
    {
        InitializeComponent();
        DataContext = App.AiStudioVm;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => App.AiStudioVm.RefreshCommand.Execute(null);
}
