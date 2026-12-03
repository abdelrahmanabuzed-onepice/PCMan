using PCMan.Models;

namespace PCMan.Interfaces;

/// <summary>
/// Scans installed games and launches them.
/// </summary>
public interface IGameLibraryService
{
    Task<IReadOnlyList<GameEntry>> ScanInstalledGamesAsync(CancellationToken cancellationToken = default);
    bool LaunchGame(GameEntry game);
}
