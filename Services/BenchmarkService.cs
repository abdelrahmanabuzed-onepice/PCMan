using System.Diagnostics;
using System.Globalization;
using System.IO;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Built-in frame-pacing CPU compute &amp; memory throughput benchmark.
/// </summary>
public sealed class BenchmarkService : IBenchmarkService
{
    private readonly IHardwareMonitorService _hardwareMonitor;

    public BenchmarkService(IHardwareMonitorService hardwareMonitor)
    {
        _hardwareMonitor = hardwareMonitor;
    }

    public Task<BenchmarkResult> RunBenchmarkAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            double tempBefore = _hardwareMonitor.GetSnapshot().CpuTempCelsius;

            // 1. Frame-pacing simulation (180 frames)
            var sw = new Stopwatch();
            var times = new List<double>(180);
            for (int f = 0; f < 180; f++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sw.Restart();
                double acc = 0;
                for (int i = 1; i <= 25000; i++)
                {
                    acc += Math.Sqrt(i);
                }
                sw.Stop();
                if (acc > 0)
                {
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
            }

            times.Sort();
            double avg = Math.Round(times.Average(), 2);
            double p95 = Math.Round(times[(int)(times.Count * 0.95)], 2);
            double spike = Math.Round(times[^1], 2);

            // 2. RAM copy speed micro-benchmark (128 MB total transferred via 16 MB buffers x 8 passes to avoid 256 MB LOH spike)
            const int chunkBytes = 16 * 1024 * 1024;
            const int passes = 8;
            var src = new byte[chunkBytes];
            var dst = new byte[chunkBytes];
            sw.Restart();
            for (int p = 0; p < passes; p++)
            {
                Buffer.BlockCopy(src, 0, dst, 0, chunkBytes);
            }
            sw.Stop();
            double ramSpeed = sw.Elapsed.TotalSeconds > 0
                ? Math.Round(128.0 / sw.Elapsed.TotalSeconds, 0)
                : 0;

            double tempAfter = _hardwareMonitor.GetSnapshot().CpuTempCelsius;
            int score = SystemMetricsHelper.ComputeBenchmarkScore(avg, ramSpeed);

            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PCMan",
                    "Logs");
                if (!DiagnosticLogHelper.HasSymlinkOrJunctionInPath(logDir))
                {
                    Directory.CreateDirectory(logDir);
                    string csvPath = Path.Combine(logDir, "benchmarks.csv");
                    if (!DiagnosticLogHelper.HasSymlinkOrJunctionInPath(csvPath))
                    {
                        string row = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{DateTime.Now:O},{avg:0.00},{p95:0.00},{spike:0.00},{ramSpeed:0},{tempBefore:0.0},{tempAfter:0.0},{score}{Environment.NewLine}");
                        File.AppendAllText(csvPath, row);
                    }
                }
            }
            catch
            {
                // Ignore benchmark CSV write errors.
            }

            return new BenchmarkResult(avg, p95, spike, ramSpeed, tempBefore, tempAfter, score);
        }, cancellationToken);
    }
}
