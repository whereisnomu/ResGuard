using System.Windows;
using System.Windows.Media;

namespace ResGuard.Gui;

/// <summary>Swaps the dynamic brush resources between the light and dark palettes.</summary>
internal static class Theme
{
    public static void Apply(ResourceDictionary resources, bool dark)
    {
        ArgumentNullException.ThrowIfNull(resources);

        Set(resources, "AppBackground", dark ? "#111318" : "#F5F6F8");
        Set(resources, "CardBackground", dark ? "#1B1E24" : "#FFFFFF");
        Set(resources, "CardBorder", dark ? "#2A2F38" : "#E3E6EA");
        Set(resources, "PrimaryText", dark ? "#E8EAED" : "#111827");
        Set(resources, "SecondaryText", dark ? "#A0A6B0" : "#6B7280");
        Set(resources, "Accent", dark ? "#4C8DFF" : "#2D6CDF");
        Set(resources, "AccentText", dark ? "#0B0D10" : "#FFFFFF");
        Set(resources, "SecondaryButtonBackground", dark ? "#262B33" : "#EEF1F5");
        Set(resources, "SecondaryButtonHover", dark ? "#303641" : "#E2E7EE");
        Set(resources, "SecondaryButtonText", dark ? "#E8EAED" : "#1F2937");
        Set(resources, "InputBackground", dark ? "#14171C" : "#FFFFFF");
        Set(resources, "InputForeground", dark ? "#E8EAED" : "#111827");
        Set(resources, "InputBorder", dark ? "#38404C" : "#C9CED6");
        Set(resources, "LogBackground", dark ? "#0E1116" : "#FAFAFA");
        Set(resources, "LogForeground", dark ? "#C9D1D9" : "#1F2937");
        Set(resources, "WarningBackground", dark ? "#3A2F14" : "#FFF4CE");
        Set(resources, "WarningBorder", dark ? "#6B5620" : "#E0C060");
        Set(resources, "StatusBackground", dark ? "#173A1F" : "#E8F5E9");
        Set(resources, "StatusForeground", dark ? "#7BD88F" : "#2E7D32");
        Set(resources, "TabSelectedBackground", dark ? "#1B1E24" : "#FFFFFF");
        Set(resources, "TabHoverBackground", dark ? "#242A33" : "#F0F2F5");
    }

    private static void Set(ResourceDictionary resources, string key, string color)
    {
        resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }
}
