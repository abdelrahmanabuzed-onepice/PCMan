using System.Globalization;

namespace PCMan.Helpers;

/// <summary>
/// Pure, deterministic calculation and display-formatting helpers for hardware telemetry,
/// storage, battery wear, privacy scoring, and benchmark scoring.
/// </summary>
public static class SystemMetricsHelper
{
    public static int ComputeHealthScore(double cpuTempCelsius, double ramLoadPercent)
    {
        double safeTemp = double.IsFinite(cpuTempCelsius) ? Math.Max(0, cpuTempCelsius) : 0;
        double safeRam = double.IsFinite(ramLoadPercent) ? Math.Clamp(ramLoadPercent, 0, 100) : 0;

        int tempPenalty = safeTemp > 70 ? (int)Math.Min(35, (safeTemp - 70) * 1.5) : 0;
        int ramPenalty = safeRam > 80 ? (int)Math.Min(30, (safeRam - 80) * 1.5) : 0;
        return Math.Clamp(100 - tempPenalty - ramPenalty, 25, 100);
    }

    public static string ClassifyThermalStatus(double cpuTempCelsius)
    {
        if (!double.IsFinite(cpuTempCelsius))
        {
            return "COOL";
        }

        return cpuTempCelsius >= 80 ? "HOT" : cpuTempCelsius >= 65 ? "WARM" : "COOL";
    }

    public static string FormatTemperature(double tempCelsius)
        => double.IsFinite(tempCelsius) && tempCelsius > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{tempCelsius:0.0} °C")
            : "N/A";

    public static string FormatClockMhz(double clockMhz)
        => double.IsFinite(clockMhz) && clockMhz > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{clockMhz:0} MHz")
            : "N/A";

    public static string FormatPowerWatts(double watts)
        => double.IsFinite(watts) && watts > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{watts:0.0} W")
            : "AC / Auto";

    public static string FormatFanRpm(double rpm)
        => double.IsFinite(rpm) && rpm > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{rpm:0} RPM")
            : "Auto (EC)";

    public static string FormatVram(double usedMb, double totalMb)
        => double.IsFinite(totalMb) && totalMb > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, usedMb):0} / {totalMb:0} MB")
            : "N/A";

    public static string FormatSharedGpuMemory(double usedMb, double totalGb)
        => double.IsFinite(totalGb) && totalGb > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, usedMb) / 1024.0:0.0} / {totalGb:0.0} GB")
            : "N/A";

    public static string FormatRamUsage(double usedGb, double totalGb)
        => double.IsFinite(totalGb) && totalGb > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, usedGb):0.0} / {totalGb:0.0} GB")
            : "N/A";

    public static string FormatUptime(TimeSpan uptime)
    {
        TimeSpan safe = uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime;
        return string.Create(CultureInfo.InvariantCulture, $"Uptime: {(int)safe.TotalHours:00}:{safe.Minutes:00}:{safe.Seconds:00}");
    }

    public static string FormatDiskSizeFromBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "Unknown";
        }

        double gb = bytes / (1024.0 * 1024.0 * 1024.0);
        return gb >= 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(gb / 1024.0, 2)} TB")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(gb, 0)} GB");
    }

    public static string FormatNetworkSpeedFromBps(long bps)
    {
        if (bps <= 0 || bps >= 1_000_000_000_000)
        {
            return "N/A";
        }

        double mbps = bps / 1_000_000.0;
        return mbps >= 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(mbps / 1000.0, 1)} Gbps")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(mbps, 0)} Mbps");
    }

    public static (double UsedGb, double TotalGb, double UsedPercent) ComputeDriveMetrics(long totalBytes, long freeBytes)
    {
        if (totalBytes <= 0)
        {
            return (0, 0, 0);
        }

        long clampedFree = Math.Clamp(freeBytes, 0, totalBytes);
        double totalGb = Math.Round(totalBytes / (1024.0 * 1024.0 * 1024.0), 1);
        double freeGb = Math.Round(clampedFree / (1024.0 * 1024.0 * 1024.0), 1);
        double usedGb = Math.Round(Math.Max(0, totalGb - freeGb), 1);
        double pct = totalGb > 0 ? Math.Round((usedGb / totalGb) * 100.0, 1) : 0;
        return (usedGb, totalGb, pct);
    }

    public static double ComputeBatteryWearPercent(double designedCapacity, double fullChargedCapacity)
    {
        if (!double.IsFinite(designedCapacity) || !double.IsFinite(fullChargedCapacity) ||
            designedCapacity <= 0 || fullChargedCapacity <= 0)
        {
            return 0;
        }

        return Math.Round(Math.Max(0, (1.0 - (fullChargedCapacity / designedCapacity)) * 100.0), 1);
    }

    public static int ComputeBenchmarkScore(double avgFrameMs, double ramSpeedMbPerSec)
    {
        double safeAvg = double.IsFinite(avgFrameMs) ? Math.Max(0.5, avgFrameMs) : 0.5;
        double safeRam = double.IsFinite(ramSpeedMbPerSec) ? Math.Max(0, ramSpeedMbPerSec) : 0;
        return (int)Math.Clamp(Math.Round((1000.0 / safeAvg) * 10.0 + (safeRam / 50.0)), 100, 9999);
    }

    public static int ComputePrivacyCleanScore(int recentFileCount)
    {
        int safeCount = Math.Max(0, recentFileCount);
        int penalty = Math.Min(60, safeCount * 2);
        return Math.Max(20, 100 - penalty);
    }

    public static int ClampCpuCapPercent(int maxPercent)
        => Math.Clamp(maxPercent, 50, 100);

    public static double? ConvertAcpiKelvinToCelsius(double kelvin)
    {
        if (!double.IsFinite(kelvin))
        {
            return null;
        }

        double celsius = kelvin - 273.15;
        return celsius is >= 10 and <= 115 ? celsius : null;
    }
}
