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

    private const int DefaultScanCooldownMs = 4500;
    private readonly object _cacheLock = new();
    private readonly int _scanCooldownMs;
    private long _lastScanTicks;
    private bool _hasCachedScan;
    private string? _cachedGameName;

    public GameDetectorService(int scanCooldownMs = DefaultScanCooldownMs)
    {
        _scanCooldownMs = Math.Max(0, scanCooldownMs);
    }

    public string? DetectRunningGameName(IEnumerable<string>? extraProcessNames = null)
    {
        HashSet<string>? extras = extraProcessNames is null
            ? null
            : new HashSet<string>(extraProcessNames, StringComparer.OrdinalIgnoreCase);

        if (extras is null && _scanCooldownMs > 0)
        {
            lock (_cacheLock)
            {
                long now = Environment.TickCount64;
                if (_hasCachedScan && now - _lastScanTicks < _scanCooldownMs)
                {
                    return _cachedGameName;
                }
            }
        }

        string? detected = null;
        foreach (Process proc in Process.GetProcesses())
        {
            try
            {
                string name = proc.ProcessName;
                if (KnownGameExecutables.TryGetValue(name, out string? friendly))
                {
                    detected = friendly;
                    break;
                }

                if (extras is not null && extras.Contains(name))
                {
                    detected = name;
                    break;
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

        if (extras is null && _scanCooldownMs > 0)
        {
            lock (_cacheLock)
            {
                _cachedGameName = detected;
                _lastScanTicks = Environment.TickCount64;
                _hasCachedScan = true;
            }
        }

        return detected;
    }
}
