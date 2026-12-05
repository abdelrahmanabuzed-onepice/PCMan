using Microsoft.Win32;
using PCMan.Interfaces;
using PCMan.Models;

namespace PCMan.Services;

/// <summary>
/// Reads and toggles safe Windows gaming latency tweaks (Game DVR, Mouse Acceleration, Network Throttling, HAGS).
/// </summary>
public sealed class GamingTweaksService : IGamingTweaksService
{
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
            int val = disable ? 0 : 1;
            using RegistryKey? k1 = Registry.CurrentUser.CreateSubKey(@"System\GameConfigStore");
            k1?.SetValue("GameDVR_Enabled", val, RegistryValueKind.DWord);
            using RegistryKey? k2 = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR");
            k2?.SetValue("AppCaptureEnabled", val, RegistryValueKind.DWord);
            return disable ? "Game DVR background capture disabled (lower FPS overhead)." : "Game DVR restored to enabled.";
        }
        catch (Exception ex)
        {
            return $"Game DVR update failed: {ex.Message}";
        }
    }

    public string SetRawMouseInput(bool enable)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(@"Control Panel\Mouse");
            key?.SetValue("MouseSpeed", enable ? "0" : "1", RegistryValueKind.String);
            key?.SetValue("MouseThreshold1", enable ? "0" : "6", RegistryValueKind.String);
            key?.SetValue("MouseThreshold2", enable ? "0" : "10", RegistryValueKind.String);
            return enable ? "Mouse acceleration disabled (1:1 Raw Input — sign out/in to apply everywhere)." : "Mouse acceleration restored.";
        }
        catch (Exception ex)
        {
            return $"Mouse setting update failed: {ex.Message}";
        }
    }

    public string SetNetworkThrottlingDisabled(bool disable)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile");
            int val = disable ? unchecked((int)0xFFFFFFFF) : 10;
            key?.SetValue("NetworkThrottlingIndex", val, RegistryValueKind.DWord);
            return disable ? "Windows Network Throttling disabled for gaming packets." : "Network Throttling restored to default (10).";
        }
        catch (Exception ex)
        {
            return $"Network Throttling tweak failed (Admin required): {ex.Message}";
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
