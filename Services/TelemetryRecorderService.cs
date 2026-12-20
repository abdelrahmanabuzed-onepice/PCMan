using System.Globalization;
using System.IO;
using System.Text;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Thread-safe, culture-invariant CSV telemetry recorder storing logs under %LocalAppData%\PCMan\Logs.
/// </summary>
public sealed class TelemetryRecorderService : ITelemetryRecorderService, IDisposable
{
    private const string CsvHeader =
        "Timestamp,CpuLoadPercent,CpuTempC,CpuClockMhz,CpuPowerW,CpuFanRpm,GpuLoadPercent,GpuTempC,GpuVramUsedMb,RamUsedGb,RamTotalGb,RamLoadPercent,HealthScore";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly object _sync = new();
    private readonly string _logsDirectory;
    private StreamWriter? _activeWriter;

    public bool IsRecording { get; private set; }
    public string? CurrentFilePath { get; private set; }
    public int RecordedSamples { get; private set; }
    public string? LastError { get; private set; }
    public string LogsDirectory => _logsDirectory;

    public TelemetryRecorderService(string? customLogsDirectory = null)
    {
        _logsDirectory = string.IsNullOrWhiteSpace(customLogsDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan", "Logs")
            : customLogsDirectory;
    }

    public string StartRecording()
    {
        lock (_sync)
        {
            if (IsRecording && !string.IsNullOrWhiteSpace(CurrentFilePath))
            {
                return CurrentFilePath;
            }

            if (string.IsNullOrWhiteSpace(_logsDirectory) || _logsDirectory.Any(char.IsControl)
                || DiagnosticLogHelper.HasSymlinkOrJunctionInPath(_logsDirectory))
            {
                throw new UnauthorizedAccessException(
                    DiagnosticLogHelper.SanitizeLogText($"Refused unsafe symlink/junction telemetry log directory: '{_logsDirectory}'"));
            }

            Directory.CreateDirectory(_logsDirectory);
            if (DiagnosticLogHelper.HasSymlinkOrJunctionInPath(_logsDirectory))
            {
                throw new UnauthorizedAccessException(
                    DiagnosticLogHelper.SanitizeLogText($"Refused unsafe symlink/junction telemetry log directory: '{_logsDirectory}'"));
            }

            string fileName = $"telemetry_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            string fullPath = DiagnosticLogHelper.WriteAtomicUtf8Text(
                Path.Combine(_logsDirectory, fileName),
                CsvHeader + Environment.NewLine,
                Utf8NoBom);

            CloseActiveWriterNoLock();
            var stream = new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _activeWriter = new StreamWriter(stream, Utf8NoBom) { AutoFlush = true };

            CurrentFilePath = fullPath;
            RecordedSamples = 0;
            LastError = null;
            IsRecording = true;
            return fullPath;
        }
    }

    public void RecordSample(HardwareSnapshot snapshot, int healthScore)
    {
        lock (_sync)
        {
            if (!IsRecording || string.IsNullOrWhiteSpace(CurrentFilePath))
            {
                return;
            }

            try
            {
                var fi = new FileInfo(CurrentFilePath);
                if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0 || fi.LinkTarget is not null)
                {
                    LastError = DiagnosticLogHelper.SanitizeLogText(
                        $"Refused append to missing or symlink/junction CSV path: '{CurrentFilePath}'");
                    return;
                }

                string row = FormatCsvRow(DateTime.Now, snapshot, healthScore);
                if (_activeWriter is not null)
                {
                    _activeWriter.WriteLine(row);
                }
                else
                {
                    File.AppendAllText(CurrentFilePath, row + Environment.NewLine, Utf8NoBom);
                }
                RecordedSamples++;
                LastError = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                LastError = DiagnosticLogHelper.SanitizeLogText(ex.Message);
            }
        }
    }

    public string StopRecording()
    {
        lock (_sync)
        {
            if (!IsRecording)
            {
                return "CSV Recorder was not running.";
            }

            IsRecording = false;
            CloseActiveWriterNoLock();
            string safePath = DiagnosticLogHelper.SanitizeLogText(CurrentFilePath);
            string summary = $"Saved {RecordedSamples} telemetry samples -> {safePath}";
            return summary;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            IsRecording = false;
            CloseActiveWriterNoLock();
        }
    }

    private void CloseActiveWriterNoLock()
    {
        try
        {
            _activeWriter?.Dispose();
        }
        catch
        {
            // Ignore writer close failure.
        }
        finally
        {
            _activeWriter = null;
        }
    }

    public static string FormatCsvRow(DateTime timestamp, HardwareSnapshot s, int healthScore)
    {
        var inv = CultureInfo.InvariantCulture;
        static double Clean(double v) => double.IsFinite(v) ? v : 0;

        return string.Join(",",
            timestamp.ToString("yyyy-MM-dd HH:mm:ss", inv),
            Clean(s.CpuLoadPercent).ToString("0.0", inv),
            Clean(s.CpuTempCelsius).ToString("0.0", inv),
            Clean(s.CpuClockMhz).ToString("0", inv),
            Clean(s.CpuPowerWatts).ToString("0.0", inv),
            Clean(s.CpuFanRpm).ToString("0", inv),
            Clean(s.GpuLoadPercent).ToString("0.0", inv),
            Clean(s.GpuTempCelsius).ToString("0.0", inv),
            Clean(s.GpuVramUsedMb).ToString("0", inv),
            Clean(s.RamUsedGb).ToString("0.00", inv),
            Clean(s.RamTotalGb).ToString("0.00", inv),
            Clean(s.RamLoadPercent).ToString("0.0", inv),
            Math.Clamp(healthScore, 0, 100).ToString(inv));
    }

    public static string SanitizeCsvCell(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        string cleaned = DiagnosticLogHelper.SanitizeLogText(raw)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        string trimmed = cleaned.TrimStart(' ', '\t');
        if (cleaned.Length > 0 && (cleaned[0] == '\t' || (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@')))
            cleaned = "'" + cleaned;
        if (cleaned.Contains(',') || cleaned.Contains('"'))
            return $"\"{cleaned.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        return cleaned;
    }
}
