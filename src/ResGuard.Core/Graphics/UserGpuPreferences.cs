using Microsoft.Win32;
using ResGuard.Core.Watchdog;

namespace ResGuard.Core.Graphics;

public enum GpuPreference
{
    SystemDefault = 0,
    Integrated = 1,
    Discrete = 2,
}

/// <summary>
/// Per-application graphics preference stored by Windows in
/// HKCU\Software\Microsoft\DirectX\UserGpuPreferences. Takes effect when the
/// target creates its next graphics device.
/// </summary>
public static class UserGpuPreferences
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static GpuPreference Read(string executablePath)
    {
        string fullPath = Path.GetFullPath(executablePath);
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return Parse(key?.GetValue(fullPath) as string);
    }

    /// <summary>Captures the current value for the watchdog journal.</summary>
    public static RegistryValueSnapshot Capture(string executablePath)
    {
        return RegistryValueSnapshot.Capture(
            RegistryHiveKind.CurrentUser,
            KeyPath,
            Path.GetFullPath(executablePath));
    }

    public static void Apply(string executablePath, GpuPreference preference)
    {
        string fullPath = Path.GetFullPath(executablePath);
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true)
            ?? throw new InvalidOperationException($"Cannot open HKCU\\{KeyPath} for writing.");

        string updated = BuildValue(key.GetValue(fullPath) as string, preference);
        if (updated.Length == 0)
        {
            key.DeleteValue(fullPath, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(fullPath, updated, RegistryValueKind.String);
        }
    }

    public static GpuPreference Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return GpuPreference.SystemDefault;
        }

        foreach (string token in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(token["GpuPreference=".Length..], out int parsed) &&
                parsed is 1 or 2)
            {
                return (GpuPreference)parsed;
            }
        }

        return GpuPreference.SystemDefault;
    }

    public static string BuildValue(string? existingValue, GpuPreference preference)
    {
        var tokens = (existingValue ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(token => !token.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (preference != GpuPreference.SystemDefault)
        {
            tokens.Add($"GpuPreference={(int)preference}");
        }

        return tokens.Count == 0 ? string.Empty : string.Join(';', tokens) + ";";
    }
}
