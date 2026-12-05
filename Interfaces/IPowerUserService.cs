using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Inspects User PATH integrity, third-party scheduled tasks, and quick Windows admin tools.
/// </summary>
public interface IPowerUserService
{
    IReadOnlyList<PathEntryItem> InspectUserPath();
    string CleanBrokenUserPathEntries();
    Task<IReadOnlyList<ScheduledTaskItem>> GetThirdPartyScheduledTasksAsync(CancellationToken cancellationToken = default);
    Task<string> SetScheduledTaskEnabledAsync(string taskName, bool enable, CancellationToken cancellationToken = default);
    string LaunchSystemTool(string toolKey);
}
