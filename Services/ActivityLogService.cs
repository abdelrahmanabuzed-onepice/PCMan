using System.IO;
using System.Text;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Thread-safe persistent activity log in %LocalAppData%\PCMan\Logs\activity.log.
/// </summary>
public sealed class ActivityLogService : IActivityLogService
{
    private readonly object _sync = new();
    private readonly List<ActivityLogEntry> _entries = new();
    private readonly string _logPath;

    public ActivityLogService(string? customLogPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customLogPath))
        {
            _logPath = customLogPath;
        }
        else
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan", "Logs");
            Directory.CreateDirectory(dir);
            _logPath = Path.Combine(dir, "activity.log");
        }
    }

    public void Record(string category, string message)
    {
        var entry = new ActivityLogEntry(DateTime.Now, category, message);
        lock (_sync)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > 200)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }

            try
            {
                string? dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.AppendAllText(
                    _logPath,
                    $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss}] [{entry.Category}] {entry.Message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
            catch
            {
                // Ignore transient I/O errors.
            }
        }
    }

    public IReadOnlyList<ActivityLogEntry> GetRecent(int maxCount = 30)
    {
        lock (_sync)
        {
            return _entries.Take(Math.Max(1, maxCount)).ToList();
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            try
            {
                if (File.Exists(_logPath))
                {
                    File.WriteAllText(_logPath, string.Empty, Encoding.UTF8);
                }
            }
            catch
            {
                // Ignore.
            }
        }
    }
}
