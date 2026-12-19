using System.Diagnostics;
using ResGuard.Core.Graphics;

namespace ResGuard.Core.Software;

/// <summary>
/// Identifies an application from its executable metadata and process name.
/// The category is a heuristic, not a security decision; anti-cheat detection
/// is delegated to <see cref="AntiCheatDetector"/>.
/// </summary>
public static class SoftwareDetector
{
    private static readonly HashSet<string> Office = new(StringComparer.OrdinalIgnoreCase)
    {
        "EXCEL", "WINWORD", "POWERPNT", "OUTLOOK", "ONENOTE", "MSACCESS", "MSPUB",
        "VISIO", "SOFFICE", "LIBREOFFICE", "WPS", "ET", "WPP", "FOXITREADER",
    };

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "CHROME", "FIREFOX", "MSEDGE", "OPERA", "BRAVE", "VIVALDI", "IEXPLORE",
        "YANDEXBROWSER", "SAFARI",
    };

    private static readonly HashSet<string> Development = new(StringComparer.OrdinalIgnoreCase)
    {
        "DEVENV", "CODE", "RIDER64", "IDEA64", "PYCHARM64", "WEBSTORM64", "CLION64",
        "STUDIO64", "SSMS", "DOTNET", "GIT", "NODE", "PYTHON", "JAVA",
        "MSBUILD", "CMAKE", "NINJA", "CL", "GPP",
    };

    private static readonly HashSet<string> Games = new(StringComparer.OrdinalIgnoreCase)
    {
        "STEAM", "STEAMWEBHELPER", "EPICGAMESLAUNCHER", "BATTLE.NET", "BATTLENET",
        "GOGGALAXY", "UBISOFTGAMELAUNCHER", "UBISOFT CONNECT", "ORIGIN", "EAAPP",
        "ROCKSTARGAMESLAUNCHER", "MINECRAFT",
    };

    private static readonly HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase)
    {
        "VLC", "MPV", "OBS64", "POTPLAYER64", "SPOTIFY", "AUDACITY", "RESOLVE",
        "PREMIERE", "PHOTOSHOP", "GIMP", "BLENDER", "HANDBRAKE", "FL64", "FL", "FLSTUDIO",
    };

    private static readonly HashSet<string> Communication = new(StringComparer.OrdinalIgnoreCase)
    {
        "ZOOM", "TEAMS", "DISCORD", "TELEGRAM", "SKYPE", "SLACK", "WHATSAPP",
    };

    private static readonly HashSet<string> System = new(StringComparer.OrdinalIgnoreCase)
    {
        "EXPLORER", "DWM", "SVCHOST", "CSRSS", "LSASS", "WINLOGON", "SERVICES",
        "WININIT", "SMSS", "SYSTEM", "IDLE", "REGISTRY", "SPOOLSV", "RUNTIMEBROKER",
        "SIHOST", "CTFMON", "FONTDRVHOST", "AUDIODG",
    };

    private static readonly HashSet<string> Utilities = new(StringComparer.OrdinalIgnoreCase)
    {
        "NOTEPAD", "CALC", "CMD", "POWERSHELL", "PWSH", "WINDOWSTERMINAL", "CONHOST",
        "7ZFM", "WINRAR", "MSTSC", "REGEDIT", "MSPAINT", "SNIPPINGTOOL", "TASKMGR",
        "CONTROL",
    };

    public static SoftwareInfo Detect(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        string fullPath = Path.GetFullPath(executablePath);
        string processName = Path.GetFileNameWithoutExtension(fullPath);
        string? productName = null;
        string? fileDescription = null;
        string? companyName = null;
        string? fileVersion = null;

        if (File.Exists(fullPath))
        {
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(fullPath);
            productName = NullIfEmpty(version.ProductName);
            fileDescription = NullIfEmpty(version.FileDescription);
            companyName = NullIfEmpty(version.CompanyName);
            fileVersion = NullIfEmpty(version.FileVersion);
        }

        bool antiCheat = AntiCheatDetector.InspectDirectory(fullPath).IsProtected;
        SoftwareCategory category = Categorize(
            processName,
            productName,
            companyName,
            fileDescription,
            antiCheat);

        return new SoftwareInfo
        {
            ExecutablePath = fullPath,
            ProcessName = processName,
            ProductName = productName,
            FileDescription = fileDescription,
            CompanyName = companyName,
            FileVersion = fileVersion,
            Category = category,
            AntiCheatDetected = antiCheat,
        };
    }

    public static SoftwareCategory Categorize(
        string processName,
        string? productName,
        string? companyName,
        string? fileDescription,
        bool antiCheatDetected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);

        if (antiCheatDetected)
        {
            return SoftwareCategory.Game;
        }

        if (Office.Contains(processName)) return SoftwareCategory.Office;
        if (Browsers.Contains(processName)) return SoftwareCategory.Browser;
        if (Development.Contains(processName)) return SoftwareCategory.Development;
        if (Games.Contains(processName)) return SoftwareCategory.Game;
        if (Media.Contains(processName)) return SoftwareCategory.Media;
        if (Communication.Contains(processName)) return SoftwareCategory.Communication;
        if (System.Contains(processName)) return SoftwareCategory.System;
        if (Utilities.Contains(processName)) return SoftwareCategory.Utility;

        string haystack = string.Join(
            ' ',
            new[] { productName, companyName, fileDescription }
                .Where(value => !string.IsNullOrWhiteSpace(value)))
            .ToUpperInvariant();

        if (haystack.Length > 0)
        {
            if (ContainsAny(haystack, "OFFICE", "EXCEL", "WORD", "POWERPOINT")) return SoftwareCategory.Office;
            if (ContainsAny(haystack, "BROWSER", "MOZILLA", "CHROME", "EDGE")) return SoftwareCategory.Browser;
            if (ContainsAny(haystack, "JETBRAINS", "VISUAL STUDIO", "PYTHON", "GIT")) return SoftwareCategory.Development;
            if (ContainsAny(haystack, "UNITY", "UNREAL", "GAME", "VALVE", "BLIZZARD")) return SoftwareCategory.Game;
            if (ContainsAny(haystack, "ADOBE", "MEDIA", "PLAYER", "AUDIO", "VIDEO", "IMAGE-LINE", "FL STUDIO")) return SoftwareCategory.Media;
            if (ContainsAny(haystack, "ZOOM", "DISCORD", "TELEGRAM", "SLACK")) return SoftwareCategory.Communication;
            if (ContainsAny(haystack, "MICROSOFT WINDOWS", "SYSTEM")) return SoftwareCategory.System;
        }

        return SoftwareCategory.Unknown;
    }

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(needle => haystack.Contains(needle, StringComparison.Ordinal));

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
