using System.Diagnostics;
using System.Management;
using LibreHardwareMonitor.Hardware;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Multi-layer hardware telemetry service:
/// Layer 1: LibreHardwareMonitorLib (when kernel driver is permitted).
/// Layer 2: Universal Windows Performance Counters &amp; ACPI WMI Thermal Zones (works on all laptops even when WinRing0 is blocked by AV/HVCI).
/// </summary>
public sealed class HardwareMonitorService : IHardwareMonitorService
{
    private readonly Computer _computer;
    private readonly object _syncLock = new();
    private PerformanceCounter? _cpuPerfCounter;
    private double _baseCpuClockMhz;
    private double _fallbackRamTotalGb;
    private string _fallbackCpuName = "Processor";
    private string _fallbackGpuName = "Graphics";
    private bool _isOpen;
    private bool _disposed;

    public HardwareMonitorService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true
        };
    }

    public HardwareSnapshot GetSnapshot()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return CreateEmptySnapshot("Disposed");
            }

            EnsureInitialized();

            string cpuName = _fallbackCpuName;
            double cpuLoad = 0, cpuTemp = 0, cpuClock = 0, cpuPower = 0, cpuFan = 0;

            string gpuName = _fallbackGpuName;
            double gpuLoad = 0, gpuTemp = 0, gpuVramUsed = 0, gpuVramTotal = 0, gpuFan = 0;

            double ramUsed = 0, ramAvail = 0, ramLoad = 0;

            try
            {
                foreach (IHardware hardware in _computer.Hardware)
                {
                    UpdateHardwareTree(hardware);

                    switch (hardware.HardwareType)
                    {
                        case HardwareType.Cpu:
                            if (!string.IsNullOrWhiteSpace(hardware.Name))
                            {
                                cpuName = hardware.Name;
                            }
                            cpuLoad = GetSensorValue(hardware, SensorType.Load, "CPU Total") ?? cpuLoad;
                            cpuTemp = GetSensorValue(hardware, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core Average") ?? cpuTemp;
                            cpuClock = GetMaxSensorValue(hardware, SensorType.Clock, "Core") ?? cpuClock;
                            cpuPower = GetSensorValue(hardware, SensorType.Power, "CPU Package", "Package") ?? cpuPower;
                            break;

                        case HardwareType.Motherboard:
                        case HardwareType.SuperIO:
                            cpuFan = GetFirstPositiveSensorTree(hardware, SensorType.Fan) ?? cpuFan;
                            break;

                        case HardwareType.GpuNvidia:
                        case HardwareType.GpuAmd:
                        case HardwareType.GpuIntel:
                            if (!string.IsNullOrWhiteSpace(hardware.Name))
                            {
                                gpuName = hardware.Name;
                            }
                            gpuLoad = GetSensorValue(hardware, SensorType.Load, "GPU Core") ?? gpuLoad;
                            gpuTemp = GetSensorValue(hardware, SensorType.Temperature, "GPU Core") ?? gpuTemp;
                            gpuVramUsed = GetSensorValue(hardware, SensorType.SmallData, "GPU Memory Used") ?? gpuVramUsed;
                            gpuVramTotal = GetSensorValue(hardware, SensorType.SmallData, "GPU Memory Total") ?? gpuVramTotal;
                            gpuFan = GetSensorValue(hardware, SensorType.Fan, "GPU") ?? gpuFan;
                            break;

                        case HardwareType.Memory:
                            ramUsed = GetSensorValue(hardware, SensorType.Data, "Memory Used") ?? ramUsed;
                            ramAvail = GetSensorValue(hardware, SensorType.Data, "Memory Available") ?? ramAvail;
                            ramLoad = GetSensorValue(hardware, SensorType.Load, "Memory") ?? ramLoad;
                            break;
                    }
                }
            }
            catch
            {
                // Continue to universal Windows fallback layers below.
            }

            // Layer 2: Universal Windows fallback for live CPU Clock
            if (cpuClock <= 0 && _cpuPerfCounter is not null && _baseCpuClockMhz > 0)
            {
                try
                {
                    float perfPct = _cpuPerfCounter.NextValue();
                    if (perfPct > 0)
                    {
                        cpuClock = _baseCpuClockMhz * (perfPct / 100.0);
                    }
                }
                catch
                {
                    // Ignore transient counter read error.
                }
            }

            // Layer 2: Universal Windows ACPI Thermal Zones (CPUZ / LOCZ / TZ)
            (double tzCpuTemp, double tzChassisTemp) = ReadAcpiThermalZones();
            if (cpuTemp <= 0 && tzCpuTemp > 0)
            {
                cpuTemp = tzCpuTemp;
            }

            if (gpuTemp <= 0 && tzChassisTemp > 0)
            {
                gpuTemp = tzChassisTemp;
            }

            // Layer 2: Battery discharge power fallback when on battery
            if (cpuPower <= 0)
            {
                cpuPower = ReadBatteryDischargeWatts();
            }

            double ramTotal = ramUsed + ramAvail > 0 ? Math.Round(ramUsed + ramAvail, 1) : _fallbackRamTotalGb;
            double gpuSharedUsedMb = ReadGpuSharedMemoryUsedMb();
            double gpuSharedTotalGb = ramTotal > 0 ? Math.Round(ramTotal / 2.0, 1) : 0;

            return new HardwareSnapshot(
                CpuName: cpuName,
                CpuLoadPercent: Math.Round(cpuLoad, 1),
                CpuTempCelsius: Math.Round(cpuTemp, 1),
                CpuClockMhz: Math.Round(cpuClock, 0),
                CpuPowerWatts: Math.Round(cpuPower, 1),
                CpuFanRpm: Math.Round(cpuFan, 0),
                GpuName: gpuName,
                GpuLoadPercent: Math.Round(gpuLoad, 1),
                GpuTempCelsius: Math.Round(gpuTemp, 1),
                GpuVramUsedMb: Math.Round(gpuVramUsed, 0),
                GpuVramTotalMb: Math.Round(gpuVramTotal, 0),
                GpuSharedUsedMb: Math.Round(gpuSharedUsedMb, 0),
                GpuSharedTotalGb: gpuSharedTotalGb,
                GpuFanRpm: Math.Round(gpuFan, 0),
                RamUsedGb: Math.Round(ramUsed, 1),
                RamTotalGb: ramTotal,
                RamLoadPercent: Math.Round(ramLoad, 1),
                ChassisTempCelsius: Math.Round(tzChassisTemp, 1));
        }
    }

    private void EnsureInitialized()
    {
        if (_isOpen)
        {
            return;
        }

        _isOpen = true;
        try
        {
            _computer.Open();
        }
        catch
        {
            // Proceed with Windows fallback counters even if kernel driver fails.
        }

        try
        {
            _cpuPerfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
            _cpuPerfCounter.NextValue();
        }
        catch
        {
            _cpuPerfCounter = null;
        }

        QueryStaticFallbacks();
    }

    private void QueryStaticFallbacks()
    {
        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT Name, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementBaseObject obj in cpuSearcher.Get())
            {
                _fallbackCpuName = obj["Name"]?.ToString()?.Trim() ?? _fallbackCpuName;
                if (uint.TryParse(obj["MaxClockSpeed"]?.ToString(), out uint mhz))
                {
                    _baseCpuClockMhz = mhz;
                }
                break;
            }

            using var csSearcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementBaseObject obj in csSearcher.Get())
            {
                if (ulong.TryParse(obj["TotalPhysicalMemory"]?.ToString(), out ulong bytes))
                {
                    _fallbackRamTotalGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                }
                break;
            }

            using var gpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementBaseObject obj in gpuSearcher.Get())
            {
                string? name = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    _fallbackGpuName = name;
                    break;
                }
            }
        }
        catch
        {
            // Ignore WMI query errors.
        }
    }

    private static (double CpuTemp, double ChassisTemp) ReadAcpiThermalZones()
    {
        double cpuTemp = 0;
        double chassisTemp = 0;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");

            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString() ?? string.Empty;
                if (!double.TryParse(obj["Temperature"]?.ToString(), out double kelvin))
                {
                    continue;
                }

                if (SystemMetricsHelper.ConvertAcpiKelvinToCelsius(kelvin) is not double celsius)
                {
                    continue;
                }

                if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                {
                    cpuTemp = Math.Max(cpuTemp, celsius);
                }
                else if (name.Contains("LOC", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("GFX", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("EXT", StringComparison.OrdinalIgnoreCase))
                {
                    chassisTemp = Math.Max(chassisTemp, celsius);
                }
                else if (cpuTemp <= 0)
                {
                    cpuTemp = celsius;
                }
            }
        }
        catch
        {
            // ThermalZoneInformation unavailable on this board.
        }

        return (cpuTemp, chassisTemp);
    }

    private static double ReadBatteryDischargeWatts()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT DischargeRate FROM BatteryStatus");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                if (double.TryParse(obj["DischargeRate"]?.ToString(), out double milliwatts) && milliwatts > 0)
                {
                    return milliwatts / 1000.0;
                }
            }
        }
        catch
        {
            // Desktop or battery WMI unavailable.
        }

        return 0;
    }

    private static double ReadGpuSharedMemoryUsedMb()
    {
        try
        {
            var category = new PerformanceCounterCategory("GPU Adapter Memory");
            double totalBytes = 0;
            foreach (string instance in category.GetInstanceNames())
            {
                using var counter = new PerformanceCounter("GPU Adapter Memory", "Shared Usage", instance);
                totalBytes += counter.NextValue();
            }

            return totalBytes / (1024.0 * 1024.0);
        }
        catch
        {
            return 0;
        }
    }

    private static void UpdateHardwareTree(IHardware hardware)
    {
        hardware.Update();
        foreach (IHardware sub in hardware.SubHardware)
        {
            sub.Update();
        }
    }

    private static double? GetFirstPositiveSensorTree(IHardware hardware, SensorType type)
    {
        ISensor? direct = hardware.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value > 0);
        if (direct?.Value is float v)
        {
            return v;
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            ISensor? subSensor = sub.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value > 0);
            if (subSensor?.Value is float sv)
            {
                return sv;
            }
        }

        return null;
    }

    private static double? GetSensorValue(IHardware hardware, SensorType type, params string[] preferredNames)
    {
        foreach (string target in preferredNames)
        {
            ISensor? match = hardware.Sensors.FirstOrDefault(
                s => s.SensorType == type &&
                     s.Value.HasValue &&
                     s.Name.Contains(target, StringComparison.OrdinalIgnoreCase));
            if (match?.Value is float val)
            {
                return val;
            }
        }

        ISensor? fallback = hardware.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value.HasValue);
        return fallback?.Value;
    }

    private static double? GetMaxSensorValue(IHardware hardware, SensorType type, string nameContains)
    {
        var values = hardware.Sensors
            .Where(s => s.SensorType == type &&
                        s.Value.HasValue &&
                        s.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
            .Select(s => (double)s.Value!.Value)
            .ToList();

        return values.Count > 0 ? values.Max() : null;
    }

    private static HardwareSnapshot CreateEmptySnapshot(string status) => new(
        status, 0, 0, 0, 0, 0,
        status, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0);

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _cpuPerfCounter?.Dispose();
            _cpuPerfCounter = null;

            if (_isOpen)
            {
                try
                {
                    _computer.Close();
                }
                catch
                {
                    // Ignore close error.
                }
                _isOpen = false;
            }

            _disposed = true;
        }
    }
}
