using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using PCMan.Helpers;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Reads and toggles safe Windows gaming latency tweaks (Game DVR, Mouse Acceleration, Network Throttling, HAGS)
/// while persisting the user's pre-tweak values so disabling a tweak restores their actual prior configuration.
/// </summary>
public sealed class GamingTweaksService : IGamingTweaksService
{
    private readonly string _baselineFilePath;

    internal sealed record TweaksBaselineStore(
        int? PriorGameDvrEnabled = null,
        int? PriorAppCaptureEnabled = null,
        bool GameDvrCaptured = false,
        string? PriorMouseSpeed = null,
        string? PriorMouseThreshold1 = null,
        string? PriorMouseThreshold2 = null,
        bool MouseCaptured = false,
        int? PriorNetworkThrottlingIndex = null,
        bool NetworkThrottlingExisted = false,
        bool NetworkCaptured = false);

    public GamingTweaksService(string? customBaselineFilePath = null)
    {
        _baselineFilePath = string.IsNullOrWhiteSpace(customBaselineFilePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCMan", "gaming-tweaks-baseline.json")
            : customBaselineFilePath;
    }

    public GamingTweaksState ReadState()
    {
        bool dvrDisabled = ReadDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1) == 0;
        string mouseSpeed = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1");
        bool rawMouse = mouseSpeed == "0";
        int throttle = ReadDword(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10);
        bool throttleDisabled = unchecked((uint)throttle) == 0xFFFFFFFF;
        int hags = ReadDword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1);
        string hagsStatus = hags == 2 ? "Enabled (Hardware-Accelerated)" : "Disabled / Default";

        return new GamingTweaksState(dvrDisabled, rawMouse, throttleDisabled, hagsStatus);
    }

    public string SetGameDvrDisabled(bool disable)
    {
        try
        {
            TweaksBaselineStore store = LoadBaselineStore();
            if (disable && !store.GameDvrCaptured)
            {
                store = store with
                {
                    PriorGameDvrEnabled = TryReadNullableDword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled"),
                    PriorAppCaptureEnabled = TryReadNullableDword(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"),
                    GameDvrCaptured = true
                };
                SaveBaselineStore(store);
            }

            int dvrVal = disable ? 0 : (store.PriorGameDvrEnabled ?? 1);
            int capVal = disable ? 0 : (store.PriorAppCaptureEnabled ?? 1);
            using RegistryKey? k1 = Registry.CurrentUser.CreateSubKey(@"System\GameConfigStore");
            k1?.SetValue("GameDVR_Enabled", dvrVal, RegistryValueKind.DWord);
            using RegistryKey? k2 = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR");
            k2?.SetValue("AppCaptureEnabled", capVal, RegistryValueKind.DWord);

            if (!disable && store.GameDvrCaptured)
            {
                SaveBaselineStore(store with { GameDvrCaptured = false });
            }

            return disable ? "Game DVR background capture disabled (lower FPS overhead)." : "Game DVR restored to previous state.";
        }
        catch (Exception ex)
        {
            return $"Game DVR update failed: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
        }
    }

    public string SetRawMouseInput(bool enable)
    {
        try
        {
            TweaksBaselineStore store = LoadBaselineStore();
            if (enable && !store.MouseCaptured)
            {
                store = store with
                {
                    PriorMouseSpeed = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1"),
                    PriorMouseThreshold1 = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "6"),
                    PriorMouseThreshold2 = ReadString(Registry.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "10"),
                    MouseCaptured = true
                };
                SaveBaselineStore(store);
            }

            string speed = enable ? "0" : (store.PriorMouseSpeed ?? "1");
            string thresh1 = enable ? "0" : (store.PriorMouseThreshold1 ?? "6");
            string thresh2 = enable ? "0" : (store.PriorMouseThreshold2 ?? "10");

            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse");
            key?.SetValue("MouseSpeed", speed, RegistryValueKind.String);
            key?.SetValue("MouseThreshold1", thresh1, RegistryValueKind.String);
            key?.SetValue("MouseThreshold2", thresh2, RegistryValueKind.String);

            if (!enable && store.MouseCaptured)
            {
                SaveBaselineStore(store with { MouseCaptured = false });
            }

            return enable ? "Mouse acceleration disabled (1:1 Raw Input — sign out/in to apply everywhere)." : "Mouse settings restored to previous values.";
        }
        catch (Exception ex)
        {
            return $"Mouse setting update failed: {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
        }
    }

    public string SetNetworkThrottlingDisabled(bool disable)
    {
        const string subKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        const string valueName = "NetworkThrottlingIndex";

        try
        {
            TweaksBaselineStore store = LoadBaselineStore();
            if (disable && !store.NetworkCaptured)
            {
                int? existing = TryReadNullableDword(Registry.LocalMachine, subKey, valueName);
                store = store with
                {
                    PriorNetworkThrottlingIndex = existing,
                    NetworkThrottlingExisted = existing.HasValue,
                    NetworkCaptured = true
                };
                SaveBaselineStore(store);
            }

            using RegistryKey? key = Registry.LocalMachine.CreateSubKey(subKey);
            if (disable)
            {
                key?.SetValue(valueName, unchecked((int)0xFFFFFFFF), RegistryValueKind.DWord);
                return "Windows Network Throttling disabled for gaming packets.";
            }

            if (store.NetworkCaptured && !store.NetworkThrottlingExisted)
            {
                key?.DeleteValue(valueName, throwOnMissingValue: false);
            }
            else
            {
                key?.SetValue(valueName, store.PriorNetworkThrottlingIndex ?? 10, RegistryValueKind.DWord);
            }

            if (store.NetworkCaptured)
            {
                SaveBaselineStore(store with { NetworkCaptured = false });
            }

            return "Network Throttling restored to previous value.";
        }
        catch (Exception ex)
        {
            return $"Network Throttling tweak failed (Admin required): {DiagnosticLogHelper.SanitizeLogText(ex.Message)}";
        }
    }

    internal TweaksBaselineStore LoadBaselineStore()
    {
        try
        {
            if (File.Exists(_baselineFilePath) && !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(_baselineFilePath))
            {
                string json = DiagnosticLogHelper.ReadSafeTextFile(_baselineFilePath, maxBytes: 64 * 1024);
                return JsonSerializer.Deserialize<TweaksBaselineStore>(json) ?? new TweaksBaselineStore();
            }
        }
        catch
        {
            // Fall back to empty baseline store.
        }

        return new TweaksBaselineStore();
    }

    internal void SaveBaselineStore(TweaksBaselineStore store)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_baselineFilePath);
            if (!string.IsNullOrWhiteSpace(dir) && !DiagnosticLogHelper.HasSymlinkOrJunctionInPath(dir))
            {
                Directory.CreateDirectory(dir);
                DiagnosticLogHelper.WriteAtomicUtf8Text(
                    _baselineFilePath,
                    JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
            // Best-effort baseline persistence.
        }
    }

    private static int? TryReadNullableDword(RegistryKey root, string subKey, string name)
    {
        try
        {
            using RegistryKey? k = root.OpenSubKey(subKey);
            return k?.GetValue(name) is int i ? i : null;
        }
        catch
        {
            return null;
        }
    }

    private static int ReadDword(RegistryKey root, string subKey, string name, int fallback)
    {
        try
        {
            using RegistryKey? k = root.OpenSubKey(subKey);
            object? v = k?.GetValue(name);
            return v is int i ? i : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static string ReadString(RegistryKey root, string subKey, string name, string fallback)
    {
        try
        {
            using RegistryKey? k = root.OpenSubKey(subKey);
            return k?.GetValue(name)?.ToString() ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
