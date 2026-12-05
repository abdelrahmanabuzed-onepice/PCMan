using System.Windows;
using System.Windows.Media;

namespace PCMan.Helpers;

/// <summary>
/// Live Deep-Dark Designer Theme Switcher (Cryo Cyan, Obsidian Gold, Crimson ROG, Emerald Matrix).
/// </summary>
public static class ThemeHelper
{
    public static readonly IReadOnlyDictionary<string, (string Accent, string Border, string Soft)> Presets =
        new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cryo Cyan"] = ("#00E5FF", "#3300E5FF", "#1A00E5FF"),
            ["Obsidian Gold"] = ("#D4AF37", "#33D4AF37", "#1AD4AF37"),
            ["Crimson ROG"] = ("#F43F5E", "#33F43F5E", "#1AF43F5E"),
            ["Emerald Matrix"] = ("#10B981", "#3310B981", "#1A10B981")
        };

    public static bool ApplyTheme(string themeName)
    {
        if (!Presets.TryGetValue(themeName, out var colors))
        {
            return false;
        }

        if (Application.Current?.Resources is null)
        {
            return true;
        }

        var accentColor = (Color)ColorConverter.ConvertFromString(colors.Accent);
        var borderColor = (Color)ColorConverter.ConvertFromString(colors.Border);
        var softColor = (Color)ColorConverter.ConvertFromString(colors.Soft);

        Application.Current.Resources["SystemAccentColor"] = accentColor;
        Application.Current.Resources["SystemAccentColorPrimary"] = accentColor;
        SetOrUpdateBrush(Application.Current.Resources, "AppAccentBrush", accentColor);
        SetOrUpdateBrush(Application.Current.Resources, "AppBorderBrush", borderColor);
        SetOrUpdateBrush(Application.Current.Resources, "AppAccentSoftBrush", softColor);
        return true;
    }

    private static void SetOrUpdateBrush(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush existing && !existing.IsFrozen)
        {
            existing.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }
}
