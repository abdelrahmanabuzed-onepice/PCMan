using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Checks GitHub Releases API for newer semantic versions of PCMan.
/// </summary>
public interface IUpdateService
{
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
}
