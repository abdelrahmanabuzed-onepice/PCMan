using System.Security.Principal;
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
    private string _statusBadge = ResolveInitialStatusBadge();

    public static string BuildStatusBadge(bool isElevated)
        => isElevated ? "CRYO PRO • ADMIN" : "CRYO PRO • STANDARD";

    private static string ResolveInitialStatusBadge()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            bool isAdmin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            return BuildStatusBadge(isAdmin);
        }
        catch
        {
            return BuildStatusBadge(false);
        }
    }
}
