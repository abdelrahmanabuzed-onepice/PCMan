using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Manages user profiles, power plan backups, restore points, and HTML/JSON reports.
/// </summary>
public interface IProfileAndReportService
{
    IReadOnlyList<ProfilePreset> LoadProfiles();
    Task<bool> ApplyProfileAsync(ProfilePreset profile, CancellationToken cancellationToken = default);
    Task<string> BackupPowerPlanAsync(CancellationToken cancellationToken = default);
    Task<string> RestorePowerPlanAsync(CancellationToken cancellationToken = default);
    Task<string> ExportDarkHtmlReportAsync(SystemSpecs specs, HardwareSnapshot snap, int healthScore, CancellationToken cancellationToken = default);
    Task<string> ExportJsonInventoryAsync(SystemSpecs specs, HardwareSnapshot snap, CancellationToken cancellationToken = default);
}
