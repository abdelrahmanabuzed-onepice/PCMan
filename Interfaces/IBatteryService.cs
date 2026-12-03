using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Reads laptop battery health, wear level, discharge rate, and generates battery reports.
/// </summary>
public interface IBatteryService
{
    Task<BatteryHealthReport> GetBatteryHealthAsync(CancellationToken cancellationToken = default);
    Task<string> GenerateBatteryReportAsync(CancellationToken cancellationToken = default);
}
