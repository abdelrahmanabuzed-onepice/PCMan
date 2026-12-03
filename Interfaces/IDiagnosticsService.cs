using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Provides Windows repair launchers, Event Log inspection, and health report export.
/// </summary>
public interface IDiagnosticsService
{
    void LaunchElevatedCommand(string command);
    Task<IReadOnlyList<SystemEventItem>> GetRecentSystemErrorsAsync(int maxCount = 10, CancellationToken cancellationToken = default);
    Task<string> ExportHealthReportAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default);
}
