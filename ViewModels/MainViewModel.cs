using CommunityToolkit.Mvvm.ComponentModel;

namespace PCMan.ViewModels;

/// <summary>
/// Root view model for the MainWindow navigation shell.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private string _applicationTitle = "PCMan";

    [ObservableProperty]
    private string _statusBadge = "PRO EDITION • ADMIN";
}
