using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Performs startup dependency, privilege, and machine-profile checks.
/// </summary>
public interface IPreFlightService
{
    Task<PreFlightReport> RunStartupChecksAsync(CancellationToken cancellationToken = default);
}
