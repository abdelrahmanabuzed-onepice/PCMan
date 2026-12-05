using System.Globalization;

namespace PCMan.Helpers;

/// <summary>
/// Pure helper for building sparkline coordinates, session min/avg/peak summaries,
/// and dynamic cooling fan speed ratios.
/// </summary>
public static class SparklineHelper
{
    public static IReadOnlyList<(double X, double Y)> ComputeCoordinates(
        IReadOnlyList<double> samples,
        double width,
        double height,
        double minVal = 0,
        double maxVal = 100)
    {
        if (samples.Count == 0 || width <= 0 || height <= 0 || maxVal <= minVal)
        {
            return Array.Empty<(double, double)>();
        }

        var points = new List<(double X, double Y)>(samples.Count);
        double range = maxVal - minVal;

        if (samples.Count == 1)
        {
            double norm = Math.Clamp((samples[0] - minVal) / range, 0, 1);
            double y = Math.Round(height - (norm * height), 1);
            points.Add((0, y));
            points.Add((Math.Round(width, 1), y));
            return points;
        }

        double stepX = width / (samples.Count - 1);
        for (int i = 0; i < samples.Count; i++)
        {
            double val = double.IsFinite(samples[i]) ? samples[i] : minVal;
            double norm = Math.Clamp((val - minVal) / range, 0, 1);
            double x = Math.Round(i * stepX, 1);
            double y = Math.Round(height - (norm * height), 1);
            points.Add((x, y));
        }

        return points;
    }

    public static double ComputeFanSpeedRatio(double cpuTempCelsius, double cpuLoadPercent)
    {
        double tempFactor = double.IsFinite(cpuTempCelsius) && cpuTempCelsius > 0
            ? Math.Clamp((cpuTempCelsius - 35.0) / 50.0, 0, 1)
            : 0;
        double loadFactor = double.IsFinite(cpuLoadPercent)
            ? Math.Clamp(cpuLoadPercent / 100.0, 0, 1)
            : 0;

        double combined = Math.Max(tempFactor, loadFactor * 0.85);
        return Math.Round(0.65 + (combined * 2.15), 2);
    }

    public static string GetThermalHexColor(double cpuTempCelsius)
    {
        if (!double.IsFinite(cpuTempCelsius) || cpuTempCelsius <= 0)
        {
            return "#00E5FF";
        }

        return cpuTempCelsius >= 80 ? "#EF4444" : cpuTempCelsius >= 65 ? "#F59E0B" : "#00E5FF";
    }

    public static string FormatSessionStats(double minTemp, double avgTemp, double peakTemp, double peakClockMhz, double peakRamGb, int samples)
    {
        if (samples <= 0)
        {
            return "Session Stats: Collecting samples...";
        }

        string tempPart = peakTemp > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Temp Min/Avg/Peak: {minTemp:0.0}/{avgTemp:0.0}/{peakTemp:0.0}°C")
            : "Temp: N/A";
        string clockPart = peakClockMhz > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Peak Clock: {peakClockMhz:0} MHz")
            : "Peak Clock: N/A";
        string ramPart = peakRamGb > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Peak RAM: {peakRamGb:0.0} GB")
            : "Peak RAM: N/A";

        return $"{tempPart}  •  {clockPart}  •  {ramPart}  ({samples} samples)";
    }
}
