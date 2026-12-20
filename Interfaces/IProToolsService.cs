using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Provides Windows service trimming, Explorer/Display toggles, and developer port/hash utilities.
/// </summary>
public interface IProToolsService
{
    IReadOnlyList<WindowsServiceItem> GetManagedServices();
    bool TryToggleService(string serviceName, out string message);
    void ToggleDarkMode(bool dark);
    void ToggleFileExtensions(bool show);
    void RestartExplorer();

    bool TryToggleDarkMode(bool dark, out string message)
    {
        ToggleDarkMode(dark);
        message = dark ? "Windows Dark Mode enabled." : "Windows Light Mode enabled.";
        return true;
    }

    bool TryToggleFileExtensions(bool show, out string message)
    {
        ToggleFileExtensions(show);
        message = show ? "File extensions visible in Explorer." : "File extensions hidden in Explorer.";
        return true;
    }

    bool TryRestartExplorer(out string message)
    {
        RestartExplorer();
        message = "Restarted Windows Explorer.";
        return true;
    }
    Task<string> KillProcessOnPortAsync(int port, CancellationToken cancellationToken = default);
    Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default);
    string ReadHostsFile();
}
