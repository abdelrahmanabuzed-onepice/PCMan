using System.Diagnostics;
using PCMan.Interfaces;

namespace PCMan.Services;

/// <summary>
/// Watches running processes for known PC games so PCMan can auto-boost on launch and restore on exit.
/// </summary>
public sealed class GameDetectorService : IGameDetectorService
{
    private static readonly Dictionary<string, string> KnownGameExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs2"] = "Counter-Strike 2",
        ["VALORANT-Win64-Shipping"] = "VALORANT",
        ["GTA5"] = "Grand Theft Auto V",
        ["Cyberpunk2077"] = "Cyberpunk 2077",
        ["eldenring"] = "ELDEN RING",
        ["FortniteClient-Win64-Shipping"] = "Fortnite",
        ["r5apex"] = "Apex Legends",
        ["Overwatch"] = "Overwatch 2",
        ["dota2"] = "Dota 2",
        ["League of Legends"] = "League of Legends",
        ["TslGame"] = "PUBG",
        ["RustClient"] = "Rust",
        ["ForzaHorizon5"] = "Forza Horizon 5",
        ["Palworld-Win64-Shipping"] = "Palworld",
        ["witcher3"] = "The Witcher 3",
        ["RDR2"] = "Red Dead Redemption 2",
        ["cod"] = "Call of Duty"
    };

    public string? DetectRunningGameName(IEnumerable<string>? extraProcessNames = null)
    {
        HashSet<string>? extras = extraProcessNames is null
            ? null
            : new HashSet<string>(extraProcessNames, StringComparer.OrdinalIgnoreCase);

        foreach (Process proc in Process.GetProcesses())
        {
            try
            {
                string name = proc.ProcessName;
                if (KnownGameExecutables.TryGetValue(name, out string? friendly))
                {
                    return friendly;
                }

                if (extras is not null && extras.Contains(name))
                {
                    return name;
                }
            }
            catch
            {
                // Ignore inaccessible processes.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return null;
    }
}
