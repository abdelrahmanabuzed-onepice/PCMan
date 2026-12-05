using System.Windows;
using System.Windows.Input;

namespace PCMan.Views;

/// <summary>
/// Draggable always-on-top compact gaming telemetry overlay bar.
/// </summary>
public partial class MiniHudWindow : Window
{
    public MiniHudWindow()
    {
        InitializeComponent();
        DataContext = App.DashboardVm;
        Left = SystemParameters.WorkArea.Right - Width - 18;
        Top = 18;
    }

    private void OnDragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Hide();
}
