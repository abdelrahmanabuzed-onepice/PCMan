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
    private readonly List<PerformanceCounter> _gpuSharedCounters = new();
    private PerformanceCounter? _cpuPerfCounter;
    private double _baseCpuClockMhz;
    private double _fallbackRamTotalGb;
    private string _fallbackCpuName = "Processor";
    private string _fallbackGpuName = "Graphics";
    private (double CpuTemp, double ChassisTemp) _cachedAcpiZones;
    private long _lastAcpiReadTicks;
    private long _lastGpuCounterRefreshTicks;
    private bool _acpiEverQueried;
    private bool _gpuCountersInitialized;
    private bool _isOpen;
    private bool _openAttempted;
    private bool _fallbacksQueried;
    private bool _perfCounterQueried;
    private int _openAttempts;
    private long _lastOpenAttemptTicks;
    private volatile bool _disposed;
    private bool _cleanupCompleted;

    /// <summary>Most recent sanitized fallback/driver warning for diagnostics without per-tick log spam.</summary>
    public string? LastDiagnosticWarning { get; private set; }

    /// <summary>Give up re-opening the kernel driver after this many failed attempts in a session.</summary>
    private const int MaxOpenAttempts = 5;

    /// <summary>Minimum gap between Open() attempts so a blocked driver is not hammered every poll tick.</summary>
    private const int OpenRetryCooldownMs = 30_000;

    private const int AcpiCooldownWithLhmMs = 10_000;
    private const int AcpiCooldownFallbackMs = 3_000;
    private const int GpuCounterRefreshCooldownMs = 30_000;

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
        if (_disposed)
        {
            return CreateEmptySnapshot("Disposed");
        }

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
                    if (_disposed)
                    {
                        return CreateEmptySnapshot("Disposed");
                    }

                    UpdateHardwareTree(hardware);

                    switch (hardware.HardwareType)
                    {
                        case HardwareType.Cpu:
                            if (!string.IsNullOrWhiteSpace(hardware.Name))
                            {
                                cpuName = hardware.Name;
                            }
                            cpuLoad = GetSensorValue(hardware, SensorType.Load, false, "CPU Total") ?? cpuLoad;
                            cpuTemp = GetSensorValue(hardware, SensorType.Temperature, true, "Core (Tctl/Tdie)", "CPU Package", "Core Average", "CPU Core") ?? cpuTemp;
                            cpuClock = GetMaxSensorValue(hardware, SensorType.Clock, "Core") ?? cpuClock;
                            cpuPower = GetSensorValue(hardware, SensorType.Power, false, "CPU Package", "Package") ?? cpuPower;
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
                            gpuLoad = GetSensorValue(hardware, SensorType.Load, false, "GPU Core", "D3D 3D") ?? gpuLoad;
                            gpuTemp = GetSensorValue(hardware, SensorType.Temperature, true, "GPU Core", "GPU Die", "GPU Package") ?? gpuTemp;
                            gpuVramUsed = GetSensorValue(hardware, SensorType.SmallData, false, "GPU Memory Used", "D3D Dedicated Memory Used") ?? gpuVramUsed;
                            gpuVramTotal = GetSensorValue(hardware, SensorType.SmallData, false, "GPU Memory Total") ?? gpuVramTotal;
                            gpuFan = GetSensorValue(hardware, SensorType.Fan, false, "GPU") ?? gpuFan;
                            break;

                        case HardwareType.Memory:
                            ramUsed = GetSensorValue(hardware, SensorType.Data, false, "Memory Used") ?? ramUsed;
                            ramAvail = GetSensorValue(hardware, SensorType.Data, false, "Memory Available") ?? ramAvail;
                            ramLoad = GetSensorValue(hardware, SensorType.Load, false, "Memory") ?? ramLoad;
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                RecordDiagnosticOnce("LHM hardware poll", ex);
            }

            if (_disposed)
            {
                return CreateEmptySnapshot("Disposed");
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
                catch (Exception ex)
                {
                    RecordDiagnosticOnce("CPU performance counter", ex);
                }
            }

            // Layer 2: Universal Windows ACPI Thermal Zones (CPUZ / LOCZ / TZ), throttled to avoid per-tick WMI churn.
            // Only zones whose name identifies the CPU are used: an ACPI zone name carries no
            // guarantee that it measures the package, so guessing would publish a wrong CPU temperature.
            (double tzCpuTemp, double tzChassisTemp) = GetThrottledAcpiThermalZones(hasLhmCpuTemp: cpuTemp > 0);
            if (cpuTemp <= 0 && tzCpuTemp > 0)
            {
                cpuTemp = tzCpuTemp;
            }

            // GPU core temperature and CPU package power are only reported when a real sensor supplies
            // them; a chassis zone is not a GPU temperature and battery discharge is not CPU power.

            double ramTotal = ramUsed + ramAvail > 0 ? Math.Round(ramUsed + ramAvail, 1) : _fallbackRamTotalGb;
            double gpuSharedUsedMb = ReadCachedGpuSharedMemoryUsedMb();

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
                GpuSharedTotalGb: 0,
                GpuFanRpm: Math.Round(gpuFan, 0),
                RamUsedGb: Math.Round(ramUsed, 1),
                RamTotalGb: ramTotal,
                RamLoadPercent: Math.Round(ramLoad, 1),
                ChassisTempCelsius: Math.Round(tzChassisTemp, 1));
        }
    }

    private void EnsureInitialized()
    {
        if (!_fallbacksQueried)
        {
            _fallbacksQueried = true;
            QueryStaticFallbacks();
        }

        // Initialize the Layer-2 CPU performance counter BEFORE attempting _computer.Open(),
        // because this fallback is specifically needed when WinRing0 / Open() is blocked.
        if (!_perfCounterQueried)
        {
            _perfCounterQueried = true;
            try
            {
                _cpuPerfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
                _cpuPerfCounter.NextValue();
            }
            catch (Exception ex)
            {
                _cpuPerfCounter = null;
                RecordDiagnosticOnce("CPU performance counter init", ex);
            }
        }

        if (_isOpen)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (_openAttempts >= MaxOpenAttempts ||
            (_openAttempts > 0 && now - _lastOpenAttemptTicks < OpenRetryCooldownMs))
        {
            return;
        }

        _openAttempts++;
        _lastOpenAttemptTicks = now;
        _openAttempted = true;

        try
        {
            _computer.Open();
            _isOpen = true;
        }
        catch (Exception ex)
        {
            // Clean up any partially added hardware groups before a subsequent retry.
            try
            {
                _computer.Close();
            }
            catch
            {
                // Ignore cleanup failure after partial open.
            }

            RecordDiagnosticOnce($"LibreHardwareMonitor Open attempt {_openAttempts}/{MaxOpenAttempts}", ex);
        }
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
        catch (Exception ex)
        {
            RecordDiagnosticOnce("Static WMI hardware fallbacks", ex);
        }
    }

    private (double CpuTemp, double ChassisTemp) GetThrottledAcpiThermalZones(bool hasLhmCpuTemp)
    {
        long now = Environment.TickCount64;
        int cooldownMs = hasLhmCpuTemp ? AcpiCooldownWithLhmMs : AcpiCooldownFallbackMs;
        if (_acpiEverQueried && now - _lastAcpiReadTicks < cooldownMs)
        {
            return _cachedAcpiZones;
        }

        _acpiEverQueried = true;
        _lastAcpiReadTicks = now;
        _cachedAcpiZones = ReadAcpiThermalZones();
        return _cachedAcpiZones;
    }

    private (double CpuTemp, double ChassisTemp) ReadAcpiThermalZones()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");

            var rawZones = new List<(string Name, double Kelvin)>();
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                using (obj)
                {
                    string name = obj["Name"]?.ToString() ?? string.Empty;
                    if (double.TryParse(obj["Temperature"]?.ToString(), out double kelvin))
                    {
                        rawZones.Add((name, kelvin));
                    }
                }
            }

            return ClassifyAcpiThermalZones(rawZones);
        }
        catch (Exception ex)
        {
            RecordDiagnosticOnce("ACPI ThermalZoneInformation WMI", ex);
            return (0, 0);
        }
    }

    /// <summary>
    /// Pure classifier for ACPI thermal zones: assigns CPU temperature only when the zone name explicitly
    /// identifies CPU, and chassis temperature only for LOC/GFX/EXT zones. Never guesses unlabelled zones.
    /// </summary>
    public static (double CpuTemp, double ChassisTemp) ClassifyAcpiThermalZones(
        IEnumerable<(string Name, double Kelvin)> zones)
    {
        double cpuTemp = 0;
        double chassisTemp = 0;
        if (zones is null)
        {
            return (0, 0);
        }

        foreach (var (name, kelvin) in zones)
        {
            if (SystemMetricsHelper.ConvertAcpiKelvinToCelsius(kelvin) is not double celsius)
            {
                continue;
            }

            string safeName = name ?? string.Empty;
            if (safeName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
            {
                cpuTemp = Math.Max(cpuTemp, celsius);
            }
            else if (safeName.Contains("LOC", StringComparison.OrdinalIgnoreCase) ||
                     safeName.Contains("GFX", StringComparison.OrdinalIgnoreCase) ||
                     safeName.Contains("EXT", StringComparison.OrdinalIgnoreCase))
            {
                chassisTemp = Math.Max(chassisTemp, celsius);
            }
        }

        return (cpuTemp, chassisTemp);
    }

    private double ReadCachedGpuSharedMemoryUsedMb()
    {
        try
        {
            long now = Environment.TickCount64;
            if (!_gpuCountersInitialized || now - _lastGpuCounterRefreshTicks >= GpuCounterRefreshCooldownMs)
            {
                DisposeGpuSharedCounters();
                _gpuCountersInitialized = true;
                _lastGpuCounterRefreshTicks = now;

                var category = new PerformanceCounterCategory("GPU Adapter Memory");
                foreach (string instance in category.GetInstanceNames())
                {
                    _gpuSharedCounters.Add(new PerformanceCounter("GPU Adapter Memory", "Shared Usage", instance, readOnly: true));
                }
            }

            double totalBytes = 0;
            foreach (PerformanceCounter counter in _gpuSharedCounters)
            {
                totalBytes += counter.NextValue();
            }

            return totalBytes / (1024.0 * 1024.0);
        }
        catch (Exception ex)
        {
            DisposeGpuSharedCounters();
            RecordDiagnosticOnce("GPU Adapter Memory counters", ex);
            return 0;
        }
    }

    private void DisposeGpuSharedCounters()
    {
        foreach (PerformanceCounter counter in _gpuSharedCounters)
        {
            try
            {
                counter.Dispose();
            }
            catch
            {
                // Ignore counter disposal error.
            }
        }
        _gpuSharedCounters.Clear();
    }

    private void RecordDiagnosticOnce(string context, Exception ex)
    {
        string sanitized = DiagnosticLogHelper.SanitizeLogText($"{context}: {ex.GetType().Name} - {ex.Message}");
        if (!string.Equals(LastDiagnosticWarning, sanitized, StringComparison.Ordinal))
        {
            LastDiagnosticWarning = sanitized;
            Trace.TraceWarning($"[PCMan.HardwareMonitor] {sanitized}");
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
        if (direct?.Value is float v && double.IsFinite(v))
        {
            return v;
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            ISensor? subSensor = sub.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value > 0);
            if (subSensor?.Value is float sv && double.IsFinite(sv))
            {
                return sv;
            }
        }

        return null;
    }

    private static double? GetSensorValue(
        IHardware hardware,
        SensorType type,
        bool excludeHotspotAndJunction,
        params string[] preferredNames)
        => SelectSensorValue(
            hardware.Sensors.Select(s => (s.Name ?? string.Empty, s.SensorType, s.Value)),
            type,
            excludeHotspotAndJunction,
            preferredNames);

    /// <summary>
    /// Selects a finite sensor reading matching <paramref name="preferredNames"/> in priority order
    /// (exact match before substring match). Never falls back to an arbitrary unrequested sensor of the same
    /// <see cref="SensorType"/>, preventing GPU Hot Spot, Memory Junction, or Used-VRAM sensors from being misreported.
    /// </summary>
    public static double? SelectSensorValue(
        IEnumerable<(string Name, SensorType Type, float? Value)> sensors,
        SensorType type,
        bool excludeHotspotAndJunction = false,
        params string[] preferredNames)
    {
        if (sensors is null || preferredNames is null || preferredNames.Length == 0)
        {
            return null;
        }

        var candidates = sensors
            .Where(s => s.Type == type && s.Value is float v && float.IsFinite(v))
            .ToList();

        if (candidates.Count == 0)
        {
            return null;
        }

        foreach (string target in preferredNames)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            var exact = candidates.FirstOrDefault(s => s.Name.Equals(target, StringComparison.OrdinalIgnoreCase));
            if (exact.Value is float exactVal)
            {
                return exactVal;
            }

            var partial = candidates.FirstOrDefault(s =>
                s.Name.Contains(target, StringComparison.OrdinalIgnoreCase) &&
                (!excludeHotspotAndJunction || !IsHotspotOrNonCoreTempName(s.Name)));
            if (partial.Value is float partialVal)
            {
                return partialVal;
            }
        }

        return null;
    }

    private static bool IsHotspotOrNonCoreTempName(string sensorName)
        => sensorName.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
           sensorName.Contains("Hotspot", StringComparison.OrdinalIgnoreCase) ||
           sensorName.Contains("Junction", StringComparison.OrdinalIgnoreCase) ||
           sensorName.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
           sensorName.Contains("VRM", StringComparison.OrdinalIgnoreCase);

    private static double? GetMaxSensorValue(IHardware hardware, SensorType type, string nameContains)
    {
        var values = hardware.Sensors
            .Where(s => s.SensorType == type &&
                        s.Value is float v &&
                        float.IsFinite(v) &&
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
        // Signal disposal before taking _syncLock so any in-flight GetSnapshot exits early.
        _disposed = true;

        lock (_syncLock)
        {
            if (_cleanupCompleted)
            {
                return;
            }

            _cpuPerfCounter?.Dispose();
            _cpuPerfCounter = null;
            DisposeGpuSharedCounters();

            if (_isOpen || _openAttempted)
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
                _openAttempted = false;
            }

            _cleanupCompleted = true;
        }
    }
}
