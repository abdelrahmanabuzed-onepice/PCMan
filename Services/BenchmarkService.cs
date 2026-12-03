using System.Diagnostics;
using System.IO;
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

            // 2. RAM allocation & copy speed micro-benchmark (128 MB)
            const int bytesCount = 128 * 1024 * 1024;
            var src = new byte[bytesCount];
            var dst = new byte[bytesCount];
            sw.Restart();
            Buffer.BlockCopy(src, 0, dst, 0, bytesCount);
            sw.Stop();
            double ramSpeed = sw.Elapsed.TotalSeconds > 0
                ? Math.Round(128.0 / sw.Elapsed.TotalSeconds, 0)
                : 0;

            double tempAfter = _hardwareMonitor.GetSnapshot().CpuTempCelsius;
            int score = (int)Math.Clamp(Math.Round((1000.0 / Math.Max(0.5, avg)) * 10.0 + (ramSpeed / 50.0)), 100, 9999);

            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PCMan",
                    "Logs");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(
                    Path.Combine(logDir, "benchmarks.csv"),
                    $"{DateTime.Now:O},{avg},{p95},{spike},{ramSpeed},{tempBefore},{tempAfter},{score}{Environment.NewLine}");
            }
            catch
            {
                // Ignore benchmark CSV write errors.
            }

            return new BenchmarkResult(avg, p95, spike, ramSpeed, tempBefore, tempAfter, score);
        }, cancellationToken);
    }
}
