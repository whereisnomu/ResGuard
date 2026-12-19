using System.Windows;
using System.Windows.Media;

namespace ResGuard.Gui;

internal enum ThemeKind
{
    Light,
    Dark,
    Retro,
}

/// <summary>Swaps the dynamic brush resources between the light, dark and retro palettes.</summary>
internal static class Theme
{
    public static void Apply(ResourceDictionary resources, ThemeKind theme)
    {
        ArgumentNullException.ThrowIfNull(resources);

        Set(resources, theme, "AppBackground", "#F5F6F8", "#111318", "#050805");
        Set(resources, theme, "CardBackground", "#FFFFFF", "#1B1E24", "#0A120B");
        Set(resources, theme, "CardBorder", "#E3E6EA", "#2A2F38", "#1F3A24");
        Set(resources, theme, "PrimaryText", "#111827", "#E8EAED", "#B7FFC0");
        Set(resources, theme, "SecondaryText", "#6B7280", "#A0A6B0", "#6FBF7A");
        Set(resources, theme, "Accent", "#2D6CDF", "#4C8DFF", "#00C853");
        Set(resources, theme, "AccentText", "#FFFFFF", "#0B0D10", "#051005");
        Set(resources, theme, "SecondaryButtonBackground", "#EEF1F5", "#262B33", "#122016");
        Set(resources, theme, "SecondaryButtonHover", "#E2E7EE", "#303641", "#1B3020");
        Set(resources, theme, "SecondaryButtonText", "#1F2937", "#E8EAED", "#B7FFC0");
        Set(resources, theme, "InputBackground", "#FFFFFF", "#14171C", "#060D07");
        Set(resources, theme, "InputForeground", "#111827", "#E8EAED", "#B7FFC0");
        Set(resources, theme, "InputBorder", "#C9CED6", "#38404C", "#2A5233");
        Set(resources, theme, "LogBackground", "#FAFAFA", "#0E1116", "#030603");
        Set(resources, theme, "LogForeground", "#1F2937", "#C9D1D9", "#7DFF8E");
        Set(resources, theme, "WarningBackground", "#FFF4CE", "#3A2F14", "#2A2108");
        Set(resources, theme, "WarningBorder", "#E0C060", "#6B5620", "#7A6410");
        Set(resources, theme, "StatusBackground", "#E8F5E9", "#173A1F", "#0F2A14");
        Set(resources, theme, "StatusForeground", "#2E7D32", "#7BD88F", "#6BFF7A");
        Set(resources, theme, "TabSelectedBackground", "#FFFFFF", "#1B1E24", "#0A120B");
        Set(resources, theme, "TabHoverBackground", "#F0F2F5", "#242A33", "#122016");
    }

    public static string Label(ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => "Тема: тёмная",
        ThemeKind.Retro => "Тема: ретро",
        _ => "Тема: светлая",
    };

    public static ThemeKind Next(ThemeKind theme) => theme switch
    {
        ThemeKind.Light => ThemeKind.Dark,
        ThemeKind.Dark => ThemeKind.Retro,
        _ => ThemeKind.Light,
    };

    public static ThemeKind Parse(string? value) => value?.ToUpperInvariant() switch
    {
        "DARK" => ThemeKind.Dark,
        "RETRO" => ThemeKind.Retro,
        _ => ThemeKind.Light,
    };

    public static string Name(ThemeKind theme) => theme switch
    {
        ThemeKind.Dark => "dark",
        ThemeKind.Retro => "retro",
        _ => "light",
    };

    private static void Set(
        ResourceDictionary resources,
        ThemeKind theme,
        string key,
        string light,
        string dark,
        string retro)
    {
        string color = theme switch
        {
            ThemeKind.Dark => dark,
            ThemeKind.Retro => retro,
            _ => light,
        };
        resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }
}
