using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Live CSV telemetry recorder for exporting time-series CPU, GPU, RAM, and Health Score logs.
/// </summary>
public interface ITelemetryRecorderService
{
    bool IsRecording { get; }
    string? CurrentFilePath { get; }
    int RecordedSamples { get; }
    string LogsDirectory { get; }

    string StartRecording();
    void RecordSample(HardwareSnapshot snapshot, int healthScore);
    string StopRecording();
}
