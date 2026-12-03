using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Cleans Windows recent traces, clipboard, thumbnail cache, and crash dumps.
/// </summary>
public interface IPrivacyService
{
    int GetPrivacyCleanScore();
    Task<PrivacyCleanReport> CleanAllTracesAsync(CancellationToken cancellationToken = default);
}
