using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Loads and persists PCMan user settings in LocalApplicationData.
/// </summary>
public interface ISettingsService
{
    AppSettings Load();
    void Save(AppSettings settings);
}

/// <summary>
/// Detects active game processes so PCMan can auto-boost and auto-restore.
/// </summary>
public interface IGameDetectorService
{
    string? DetectRunningGameName(IEnumerable<string>? extraProcessNames = null);
}

/// <summary>
/// Records and retrieves persistent timestamped Auto-Pilot &amp; optimization events.
/// </summary>
public interface IActivityLogService
{
    void Record(string category, string message);
    IReadOnlyList<ActivityLogEntry> GetRecent(int maxCount = 30);
    void Clear();
}
