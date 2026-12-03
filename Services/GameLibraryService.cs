using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Discovers installed Steam and Epic Games titles and launches them.
/// </summary>
public sealed partial class GameLibraryService : IGameLibraryService
{
    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();

    [GeneratedRegex("\"appid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamAppIdRegex();

    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamNameRegex();

    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamInstallDirRegex();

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
        if (string.IsNullOrWhiteSpace(game.LaunchTarget))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = game.LaunchTarget,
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
                foreach (Match match in SteamPathRegex().Matches(vdfContent))
                {
                    string folder = match.Groups[1].Value.Replace(@"\\", @"\");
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
                    string appId = SteamAppIdRegex().Match(content).Groups[1].Value;
                    string name = SteamNameRegex().Match(content).Groups[1].Value;
                    string installDir = SteamInstallDirRegex().Match(content).Groups[1].Value;

                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string fullInstallPath = Path.Combine(steamApps, "common", installDir);
                    string launchUri = string.IsNullOrWhiteSpace(appId) ? fullInstallPath : $"steam://rungameid/{appId}";

                    games.Add(new GameEntry(name, "Steam", fullInstallPath, launchUri));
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
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;

                string? displayName = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() : null;
                string? installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;
                string? launchExe = root.TryGetProperty("LaunchExecutable", out var le) ? le.GetString() : null;

                if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installLoc))
                {
                    continue;
                }

                string? target = !string.IsNullOrWhiteSpace(launchExe)
                    ? Path.Combine(installLoc, launchExe)
                    : installLoc;

                games.Add(new GameEntry(displayName, "Epic Games", installLoc, target));
            }
            catch
            {
                // Skip malformed manifest files.
            }
        }
    }
}
