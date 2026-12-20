using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCMan.Helpers;
using PCMan.Models;
using PCMan.ViewModels;
using PCMan.Views;
using Wpf.Ui.Controls;

namespace PCMan;

/// <summary>
/// Main application window hosting the WPF-UI navigation shell, Mini HUD, Pin, Command Palette (Ctrl+K), and shortcuts.
/// </summary>
public partial class MainWindow : FluentWindow
{
    private static readonly IReadOnlyList<PaletteCommandItem> AllPaletteCommands =
    [
        new("Smart Optimize Now", "Action", "action:optimize"),
        new("Silent Cool Mode (85%)", "Cooling", "action:silent_cool"),
        new("Active Cool Down (70% + Fan)", "Cooling", "action:active_cool"),
        new("Flush RAM Working Sets", "Memory", "action:flush_ram"),
        new("Toggle Mini Floating HUD", "Overlay", "action:mini_hud"),
        new("Run DNS Benchmark", "Network", "action:dns_bench"),
        new("Run Security Audit", "Security", "action:security_audit"),
        new("Export Obsidian HTML Report", "Report", "action:export_html"),
        new("Export JSON Inventory", "Report", "action:export_json"),
        new("Theme: Cryo Cyan", "Theme", "theme:Cryo Cyan"),
        new("Theme: Obsidian Gold", "Theme", "theme:Obsidian Gold"),
        new("Theme: Crimson ROG", "Theme", "theme:Crimson ROG"),
        new("Theme: Emerald Matrix", "Theme", "theme:Emerald Matrix"),
        new("Go to Dashboard", "Page", "page:dashboard"),
        new("Go to Performance", "Page", "page:performance"),
        new("Go to Network & DNS", "Page", "page:network"),
        new("Go to System Hub", "Page", "page:systemhub"),
        new("Go to Pro Tools", "Page", "page:protools"),
        new("Go to Diagnostics", "Page", "page:diagnostics")
    ];

    private MiniHudWindow? _miniHud;

    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        string savedTheme = App.Settings.Load().ThemePreset;
        ThemeHelper.ApplyTheme(savedTheme);
        RootNavigation.Navigate(typeof(DashboardPage));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _miniHud?.Close();
        _miniHud = null;
    }

    private void OnToggleMiniHudClick(object sender, RoutedEventArgs e) => ToggleMiniHud();

    private void OnTogglePinClick(object sender, RoutedEventArgs e) => TogglePin();

    private void OnTogglePaletteClick(object sender, RoutedEventArgs e) => ToggleCommandPalette();

    private void OnPaletteBackdropClick(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, CommandPaletteOverlay))
        {
            CommandPaletteOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void OnPaletteSearchChanged(object sender, TextChangedEventArgs e) => RefreshPaletteResults();

    private void OnPaletteItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string key)
        {
            CommandPaletteOverlay.Visibility = Visibility.Collapsed;
            ExecutePaletteCommand(key);
        }
    }

    public void ToggleCommandPalette()
    {
        if (CommandPaletteOverlay.Visibility == Visibility.Visible)
        {
            CommandPaletteOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        PaletteSearchBox.Text = string.Empty;
        RefreshPaletteResults();
        CommandPaletteOverlay.Visibility = Visibility.Visible;
        Dispatcher.InvokeAsync(() =>
        {
            PaletteSearchBox.Focus();
            Keyboard.Focus(PaletteSearchBox);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void RefreshPaletteResults()
    {
        string q = PaletteSearchBox.Text?.Trim() ?? string.Empty;
        PaletteResultsList.ItemsSource = string.IsNullOrEmpty(q)
            ? AllPaletteCommands.Take(8).ToList()
            : AllPaletteCommands.Where(c =>
                c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Category.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(8).ToList();
    }

    private void ExecutePaletteCommand(string key)
    {
        if (key.StartsWith("theme:", StringComparison.Ordinal))
        {
            App.ProToolsVm.SwitchThemeCommand.Execute(key["theme:".Length..]);
            return;
        }

        switch (key)
        {
            case "action:optimize": App.DashboardVm.SmartOptimizeCommand.Execute(null); break;
            case "action:silent_cool": App.PerformanceVm.EnableSilentCoolCommand.Execute(null); break;
            case "action:active_cool": App.PerformanceVm.EnableActiveCoolDownCommand.Execute(null); break;
            case "action:flush_ram": App.PerformanceVm.FlushRamCommand.Execute(null); break;
            case "action:mini_hud": ToggleMiniHud(); break;
            case "action:dns_bench": RootNavigation.Navigate(typeof(NetworkPage)); App.NetworkVm.RunDnsBenchmarkCommand.Execute(null); break;
            case "action:security_audit": RootNavigation.Navigate(typeof(ProToolsPage)); App.ProToolsVm.RunSecurityAuditCommand.Execute(null); break;
            case "action:export_html": App.DashboardVm.ExportHtmlReportCommand.Execute(null); break;
            case "action:export_json": App.DashboardVm.ExportJsonInventoryCommand.Execute(null); break;
            case "page:dashboard": RootNavigation.Navigate(typeof(DashboardPage)); break;
            case "page:performance": RootNavigation.Navigate(typeof(PerformancePage)); break;
            case "page:network": RootNavigation.Navigate(typeof(NetworkPage)); break;
            case "page:systemhub": RootNavigation.Navigate(typeof(SystemHubPage)); break;
            case "page:protools": RootNavigation.Navigate(typeof(ProToolsPage)); break;
            case "page:diagnostics": RootNavigation.Navigate(typeof(DiagnosticsPage)); break;
        }
    }

    public void ToggleMiniHud()
    {
        if (_miniHud is null)
        {
            _miniHud = new MiniHudWindow();
            _miniHud.Show();
            return;
        }

        if (_miniHud.IsVisible) _miniHud.Hide();
        else _miniHud.Show();
    }

    public void TogglePin()
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "Pinned" : "Pin";
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && CommandPaletteOverlay.Visibility == Visibility.Visible)
        {
            CommandPaletteOverlay.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5)
        {
            App.DashboardVm.RefreshCommand.Execute(null);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        {
            ToggleCommandPalette();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.O)
        {
            App.DashboardVm.SmartOptimizeCommand.Execute(null);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.M)
        {
            ToggleMiniHud();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.T)
        {
            TogglePin();
            e.Handled = true;
        }
    }
}
