using System.Globalization;
using System.IO;
using System.Text;
using PCMan.Helpers;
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

        LoadPersistedEntries();
    }

    private void LoadPersistedEntries()
    {
        try
        {
            if (!File.Exists(_logPath))
            {
                return;
            }

            foreach (string line in File.ReadLines(_logPath, Encoding.UTF8).TakeLast(200))
            {
                if (TryParseLine(line, out ActivityLogEntry? entry) && entry is not null)
                {
                    _entries.Insert(0, entry);
                }
            }
        }
        catch
        {
            // Ignore transient read errors on startup.
        }
    }

    private static bool TryParseLine(string line, out ActivityLogEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(line) || !line.StartsWith('['))
        {
            return false;
        }

        int tsEnd = line.IndexOf(']');
        if (tsEnd <= 1 ||
            !DateTime.TryParseExact(line[1..tsEnd], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime ts))
        {
            return false;
        }

        int catStart = line.IndexOf('[', tsEnd + 1);
        int catEnd = catStart >= 0 ? line.IndexOf(']', catStart + 1) : -1;
        if (catStart < 0 || catEnd <= catStart + 1)
        {
            return false;
        }

        string category = line[(catStart + 1)..catEnd];
        string message = catEnd + 2 <= line.Length ? line[(catEnd + 2)..] : string.Empty;
        entry = new ActivityLogEntry(ts, category, message);
        return true;
    }

    private static string SanitizeSingleLineField(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string cleaned = DiagnosticLogHelper.SanitizeLogText(value)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    public void Record(string category, string message)
    {
        string safeCategory = SanitizeSingleLineField(category, "General")
            .Replace('[', '(')
            .Replace(']', ')');
        string safeMessage = SanitizeSingleLineField(message, string.Empty);

        var entry = new ActivityLogEntry(DateTime.Now, safeCategory, safeMessage);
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
