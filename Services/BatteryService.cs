using System.Diagnostics;
using System.IO;
using System.Management;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Queries WMI battery status, design vs full-charge wear level, and generates battery reports.
/// </summary>
public sealed class BatteryService : IBatteryService
{
    public Task<BatteryHealthReport> GetBatteryHealthAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            int chargePct = 0;
            string powerSource = "AC Power";
            string estRuntime = "Plugged In";
            bool hasBattery = false;

            try
            {
                using var bat = new ManagementObjectSearcher("SELECT EstimatedChargeRemaining, BatteryStatus, EstimatedRunTime FROM Win32_Battery");
                foreach (ManagementBaseObject obj in bat.Get())
                {
                    hasBattery = true;
                    chargePct = Convert.ToInt32(obj["EstimatedChargeRemaining"] ?? 0);
                    int status = Convert.ToInt32(obj["BatteryStatus"] ?? 0);
                    powerSource = status == 2 ? "AC Plugged In" : "On Battery";

                    int mins = Convert.ToInt32(obj["EstimatedRunTime"] ?? 0);
                    if (status != 2 && mins > 0 && mins < 10000)
                    {
                        estRuntime = $"{mins / 60}h {mins % 60}m";
                    }
                    break;
                }
            }
            catch
            {
                // Desktop or WMI battery unavailable.
            }

            if (!hasBattery)
            {
                return new BatteryHealthReport(false, 100, "Desktop / AC Only", 0, 0, "N/A");
            }

            double dischargeWatts = 0;
            double designCap = 0;
            double fullCap = 0;

            try
            {
                using var bs = new ManagementObjectSearcher("root\\wmi", "SELECT DischargeRate FROM BatteryStatus");
                foreach (ManagementBaseObject obj in bs.Get())
                {
                    double mw = Convert.ToDouble(obj["DischargeRate"] ?? 0);
                    if (mw > 0)
                    {
                        dischargeWatts = Math.Round(mw / 1000.0, 1);
                    }
                    break;
                }

                using var staticData = new ManagementObjectSearcher("root\\wmi", "SELECT DesignedCapacity FROM BatteryStaticData");
                foreach (ManagementBaseObject obj in staticData.Get())
                {
                    designCap = Convert.ToDouble(obj["DesignedCapacity"] ?? 0);
                    break;
                }

                using var fullData = new ManagementObjectSearcher("root\\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity");
                foreach (ManagementBaseObject obj in fullData.Get())
                {
                    fullCap = Convert.ToDouble(obj["FullChargedCapacity"] ?? 0);
                    break;
                }
            }
            catch
            {
                // Some OEMs restrict root\wmi battery capacity classes.
            }

            double wearPct = (designCap > 0 && fullCap > 0)
                ? Math.Round(Math.Max(0, (1.0 - (fullCap / designCap)) * 100.0), 1)
                : 0;

            return new BatteryHealthReport(true, chargePct, powerSource, dischargeWatts, wearPct, estRuntime);
        }, cancellationToken);
    }

    public async Task<string> GenerateBatteryReportAsync(CancellationToken cancellationToken = default)
    {
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan");
        Directory.CreateDirectory(outDir);
        string reportPath = Path.Combine(outDir, "battery-report.html");

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "powercfg.exe",
            Arguments = $"/batteryreport /output \"{reportPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });

        if (proc is not null)
        {
            await proc.WaitForExitAsync(cancellationToken);
        }

        if (File.Exists(reportPath))
        {
            Process.Start(new ProcessStartInfo { FileName = reportPath, UseShellExecute = true });
            return $"Opened battery report: {reportPath}";
        }

        return "Battery report unavailable on this device.";
    }
}
