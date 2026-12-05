using PCMan.Helpers;
using Xunit;

namespace PCMan.Tests;

public sealed class SystemMetricsHelperTests
{
    [Theory]
    [InlineData(45.0, 40.0, 100)]
    [InlineData(70.0, 80.0, 100)]
    [InlineData(80.0, 50.0, 85)]   // tempPenalty = (80-70)*1.5 = 15
    [InlineData(100.0, 50.0, 65)]  // tempPenalty capped at 35
    [InlineData(50.0, 90.0, 85)]   // ramPenalty = (90-80)*1.5 = 15
    [InlineData(110.0, 100.0, 35)] // 100 - 35 - 30 = 35
    [InlineData(double.NaN, double.NaN, 100)]
    [InlineData(-10.0, -5.0, 100)]
    public void ComputeHealthScore_ReturnsExpectedClampedScore(double tempC, double ramPct, int expected)
    {
        int score = SystemMetricsHelper.ComputeHealthScore(tempC, ramPct);
        Assert.Equal(expected, score);
    }

    [Theory]
    [InlineData(0.0, "COOL")]
    [InlineData(64.9, "COOL")]
    [InlineData(65.0, "WARM")]
    [InlineData(79.9, "WARM")]
    [InlineData(80.0, "HOT")]
    [InlineData(95.0, "HOT")]
    [InlineData(double.NaN, "COOL")]
    public void ClassifyThermalStatus_ClassifiesBoundaries(double tempC, string expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.ClassifyThermalStatus(tempC));
    }

    [Fact]
    public void TelemetryFormatting_HandlesZeroAndPositiveValues()
    {
        Assert.Equal("N/A", SystemMetricsHelper.FormatTemperature(0));
        Assert.Equal("68.5 °C", SystemMetricsHelper.FormatTemperature(68.5));

        Assert.Equal("N/A", SystemMetricsHelper.FormatClockMhz(0));
        Assert.Equal("4250 MHz", SystemMetricsHelper.FormatClockMhz(4250.2));

        Assert.Equal("AC / Auto", SystemMetricsHelper.FormatPowerWatts(0));
        Assert.Equal("28.4 W", SystemMetricsHelper.FormatPowerWatts(28.4));

        Assert.Equal("Auto (EC)", SystemMetricsHelper.FormatFanRpm(0));
        Assert.Equal("2400 RPM", SystemMetricsHelper.FormatFanRpm(2400));

        Assert.Equal("N/A", SystemMetricsHelper.FormatVram(512, 0));
        Assert.Equal("2048 / 8192 MB", SystemMetricsHelper.FormatVram(2048, 8192));

        Assert.Equal("N/A", SystemMetricsHelper.FormatSharedGpuMemory(512, 0));
        Assert.Equal("1.5 / 8.0 GB", SystemMetricsHelper.FormatSharedGpuMemory(1536, 8.0));

        Assert.Equal("N/A", SystemMetricsHelper.FormatRamUsage(4, 0));
        Assert.Equal("10.2 / 16.0 GB", SystemMetricsHelper.FormatRamUsage(10.2, 16.0));
    }

    [Fact]
    public void FormatUptime_FormatsMultiDayHoursWithoutTruncation()
    {
        Assert.Equal("Uptime: 00:00:00", SystemMetricsHelper.FormatUptime(TimeSpan.FromSeconds(-5)));
        Assert.Equal("Uptime: 27:05:09", SystemMetricsHelper.FormatUptime(new TimeSpan(1, 3, 5, 9)));
    }

    [Theory]
    [InlineData(0, "Unknown")]
    [InlineData(-100, "Unknown")]
    [InlineData(512L * 1024 * 1024 * 1024, "512 GB")]
    [InlineData(2048L * 1024 * 1024 * 1024, "2 TB")]
    public void FormatDiskSizeFromBytes_FormatsGbAndTb(long bytes, string expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.FormatDiskSizeFromBytes(bytes));
    }

    [Theory]
    [InlineData(0, "N/A")]
    [InlineData(1_000_000_000_000, "N/A")]
    [InlineData(100_000_000, "100 Mbps")]
    [InlineData(2_500_000_000, "2.5 Gbps")]
    public void FormatNetworkSpeedFromBps_FormatsCorrectly(long bps, string expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.FormatNetworkSpeedFromBps(bps));
    }

    [Fact]
    public void ComputeDriveMetrics_CalculatesUsedPercentSafely()
    {
        long gb = 1024L * 1024L * 1024L;
        var (used, total, pct) = SystemMetricsHelper.ComputeDriveMetrics(500 * gb, 125 * gb);
        Assert.Equal(375.0, used);
        Assert.Equal(500.0, total);
        Assert.Equal(75.0, pct);

        Assert.Equal((0, 0, 0), SystemMetricsHelper.ComputeDriveMetrics(0, 0));
    }

    [Theory]
    [InlineData(50000, 42500, 15.0)]
    [InlineData(50000, 52000, 0.0)]
    [InlineData(0, 40000, 0.0)]
    [InlineData(50000, 0, 0.0)]
    public void ComputeBatteryWearPercent_HandlesWearAndEdgeCases(double design, double full, double expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.ComputeBatteryWearPercent(design, full));
    }

    [Theory]
    [InlineData(40, 50)]
    [InlineData(50, 50)]
    [InlineData(85, 85)]
    [InlineData(100, 100)]
    [InlineData(120, 100)]
    public void ClampCpuCapPercent_ClampsBetween50And100(int input, int expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.ClampCpuCapPercent(input));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(10, 80)]
    [InlineData(100, 40)]
    [InlineData(-3, 100)]
    public void ComputePrivacyCleanScore_ClampsMinimumAt20(int recentFiles, int expected)
    {
        Assert.Equal(expected, SystemMetricsHelper.ComputePrivacyCleanScore(recentFiles));
    }

    [Fact]
    public void ConvertAcpiKelvinToCelsius_FiltersOutOfRangeReadings()
    {
        Assert.Null(SystemMetricsHelper.ConvertAcpiKelvinToCelsius(double.NaN));
        Assert.Null(SystemMetricsHelper.ConvertAcpiKelvinToCelsius(270.0)); // -3.15 C
        Assert.Null(SystemMetricsHelper.ConvertAcpiKelvinToCelsius(450.0)); // 176.85 C
        double? valid = SystemMetricsHelper.ConvertAcpiKelvinToCelsius(323.15);
        Assert.NotNull(valid);
        Assert.Equal(50.0, valid!.Value, 2);
    }

    [Fact]
    public void ComputeBenchmarkScore_BoundsWithin100To9999()
    {
        Assert.Equal(9999, SystemMetricsHelper.ComputeBenchmarkScore(0.1, 100000));
        Assert.Equal(100, SystemMetricsHelper.ComputeBenchmarkScore(5000, 0));
    }
}
