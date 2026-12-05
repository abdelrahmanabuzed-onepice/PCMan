using PCMan.Models;

namespace PCMan.Interfaces;

public interface IGamingTweaksService
{
    GamingTweaksState ReadState();
    string SetGameDvrDisabled(bool disable);
    string SetRawMouseInput(bool enable);
    string SetNetworkThrottlingDisabled(bool disable);
}

public interface ISecurityAuditService
{
    Task<SecurityAuditReport> RunAuditAsync(CancellationToken cancellationToken = default);
}

public interface IBrowserCacheService
{
    Task<IReadOnlyList<AppCacheCleanItem>> CleanAppCachesAsync(CancellationToken cancellationToken = default);
}
