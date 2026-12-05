namespace PCMan.Models;

/// <summary>
/// Persisted user configuration for Auto-Pilot, thresholds, polling rate, and visual theme.
/// </summary>
public sealed record AppSettings(
    bool AutoCoolGuardEnabled = true,
    double AutoCoolThresholdCelsius = 82.0,
    bool AutoRamWatchdogEnabled = true,
    double RamWatchdogMinFreeGb = 1.5,
    int PollingIntervalMs = 1500,
    bool AutoGameBoostEnabled = true,
    int AutoMaintenanceMinutes = 0,
    string ThemePreset = "Cryo Cyan");

/// <summary>
/// Structured activity log entry for manual and automatic PCMan actions.
/// </summary>
public sealed record ActivityLogEntry(
    DateTime Timestamp,
    string Category,
    string Message);
