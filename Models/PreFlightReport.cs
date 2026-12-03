namespace PCMan.Models;

/// <summary>
/// Result of the startup pre-flight environment and hardware readiness check.
/// </summary>
public sealed record PreFlightReport(
    bool IsAdministrator,
    string MachineModel,
    bool IsLaptop,
    bool WmiServiceRunning,
    bool SensorsAccessible,
    string SummaryText);
