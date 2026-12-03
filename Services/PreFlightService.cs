using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Verifies Admin elevation, WMI health, machine form-factor, and hardware sensor access at startup.
/// </summary>
public sealed class PreFlightService : IPreFlightService
{
    private readonly IHardwareMonitorService _hardwareMonitor;

    public PreFlightService(IHardwareMonitorService hardwareMonitor)
    {
        _hardwareMonitor = hardwareMonitor;
    }

    public Task<PreFlightReport> RunStartupChecksAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isAdmin = CheckIsAdministrator();
            (string model, bool isLaptop) = DetectMachineProfile();
            bool wmiOk = EnsureWmiRunning();

            HardwareSnapshot snap = _hardwareMonitor.GetSnapshot();
            bool sensorsOk = snap.CpuTempCelsius > 0 || snap.CpuLoadPercent > 0 || snap.RamTotalGb > 0;

            string formFactor = isLaptop ? "Laptop" : "Desktop";
            string summary =
                $"{model} ({formFactor}) • " +
                $"Admin: {(isAdmin ? "OK" : "Limited")} • " +
                $"WMI: {(wmiOk ? "OK" : "Error")} • " +
                $"Sensors: {(sensorsOk ? "Ready" : "Unavailable")}";

            return new PreFlightReport(
                IsAdministrator: isAdmin,
                MachineModel: model,
                IsLaptop: isLaptop,
                WmiServiceRunning: wmiOk,
                SensorsAccessible: sensorsOk,
                SummaryText: summary);
        }, cancellationToken);
    }

    private static bool CheckIsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static (string Model, bool IsLaptop) DetectMachineProfile()
    {
        string manufacturer = string.Empty;
        string model = "Windows PC";
        bool isLaptop = false;

        try
        {
            using var cs = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            foreach (ManagementBaseObject obj in cs.Get())
            {
                manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? string.Empty;
                model = obj["Model"]?.ToString()?.Trim() ?? model;
                break;
            }

            using var enclosure = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
            foreach (ManagementBaseObject obj in enclosure.Get())
            {
                if (obj["ChassisTypes"] is ushort[] types)
                {
                    // Chassis types 8, 9, 10, 14, 30, 31, 32 represent Laptop / Notebook / Convertible
                    isLaptop = types.Any(t => t is 8 or 9 or 10 or 14 or 30 or 31 or 32);
                    break;
                }
            }
        }
        catch
        {
            // Fallback to defaults if WMI is restricted.
        }

        string fullModel = string.IsNullOrWhiteSpace(manufacturer) || model.StartsWith(manufacturer, StringComparison.OrdinalIgnoreCase)
            ? model
            : $"{manufacturer} {model}";

        return (fullModel, isLaptop);
    }

    private static bool EnsureWmiRunning()
    {
        try
        {
            using var sc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "query winmgmt",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (sc is null)
            {
                return false;
            }

            string output = sc.StandardOutput.ReadToEnd();
            sc.WaitForExit(3000);

            if (output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            using var startSc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "start winmgmt",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            startSc?.WaitForExit(3000);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
