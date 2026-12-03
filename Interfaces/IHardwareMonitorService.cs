using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Provides live hardware sensor telemetry.
/// </summary>
public interface IHardwareMonitorService : IDisposable
{
    /// <summary>
    /// Samples current CPU, GPU, and memory metrics.
    /// </summary>
    HardwareSnapshot GetSnapshot();
}
