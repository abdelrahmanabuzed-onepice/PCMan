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
    Task<string> KillProcessOnPortAsync(int port, CancellationToken cancellationToken = default);
    Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default);
    string ReadHostsFile();
}
