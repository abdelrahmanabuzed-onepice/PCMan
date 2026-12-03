using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Runs built-in frame-pacing CPU and memory bandwidth benchmarks.
/// </summary>
public interface IBenchmarkService
{
    Task<BenchmarkResult> RunBenchmarkAsync(CancellationToken cancellationToken = default);
}
