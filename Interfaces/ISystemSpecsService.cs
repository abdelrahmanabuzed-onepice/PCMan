using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Queries WMI for static hardware and OS specifications.
/// </summary>
public interface ISystemSpecsService
{
    Task<SystemSpecs> GetSystemSpecsAsync(CancellationToken cancellationToken = default);
}
