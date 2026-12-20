using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Discovers installed Steam and Epic Games titles and launches them.
/// </summary>
public sealed class GameLibraryService : IGameLibraryService
{
    public Task<IReadOnlyList<GameEntry>> ScanInstalledGamesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<GameEntry>>(() =>
        {
            var games = new List<GameEntry>();
            ScanSteamGames(games, cancellationToken);
            ScanEpicGames(games, cancellationToken);

            return games
                .DistinctBy(g => $"{g.Platform}:{g.Title}", StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    public bool LaunchGame(GameEntry game)
    {
        if (string.IsNullOrWhiteSpace(game.LaunchTarget) || game.LaunchTarget.Any(char.IsControl))
        {
            return false;
        }

        string target = game.LaunchTarget.Trim();
        if (Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) &&
            uri.Scheme.Equals("steam", StringComparison.OrdinalIgnoreCase))
        {
            target = uri.AbsoluteUri;
        }
        else if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                 File.Exists(target) &&
                 !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(target))
        {
            target = Path.GetFullPath(target);
        }
        else
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ScanSteamGames(List<GameEntry> games, CancellationToken ct)
    {
        string? steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
        {
            return;
        }

        var libraryFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };
        string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");

        if (File.Exists(vdfPath))
        {
            try
            {
                string vdfContent = File.ReadAllText(vdfPath);
                foreach (string folder in DiagnosticLogHelper.ParseSteamLibraryPaths(vdfContent))
                {
                    if (Directory.Exists(folder))
                    {
                        libraryFolders.Add(folder);
                    }
                }
            }
            catch
            {
                // Ignore unreadable libraryfolders.vdf and fall back to default Steam library.
            }
        }

        foreach (string folder in libraryFolders)
        {
            ct.ThrowIfCancellationRequested();
            string steamApps = Path.Combine(folder, "steamapps");
            if (!Directory.Exists(steamApps))
            {
                continue;
            }

            foreach (string acf in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string content = File.ReadAllText(acf);
                    GameEntry? entry = DiagnosticLogHelper.ParseSteamAppManifest(content, steamApps);
                    if (entry is not null)
                    {
                        games.Add(entry);
                    }
                }
                catch
                {
                    // Skip locked or malformed Steam appmanifest files.
                }
            }
        }
    }

    private static void ScanEpicGames(List<GameEntry> games, CancellationToken ct)
    {
        string manifestsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");

        if (!Directory.Exists(manifestsDir))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(manifestsDir, "*.item"))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                GameEntry? entry = DiagnosticLogHelper.ParseEpicManifestJson(File.ReadAllText(file));
                if (entry is not null)
                {
                    games.Add(entry);
                }
            }
            catch
            {
                // Skip malformed manifest files.
            }
        }
    }
}
