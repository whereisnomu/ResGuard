using System.Globalization;
using Microsoft.Win32;

namespace ResGuard.Core.Watchdog;

public enum RegistryHiveKind
{
    CurrentUser,
    LocalMachine,
    ClassesRoot,
    Users,
    CurrentConfig,
}

/// <summary>
/// A single registry value captured before a setting is changed. Restoring writes the
/// original data back, or deletes the value when it did not exist.
/// </summary>
public sealed record RegistryValueSnapshot
{
    public required RegistryHiveKind Hive { get; init; }

    public required string KeyPath { get; init; }

    public required string ValueName { get; init; }

    public bool Existed { get; init; }

    public RegistryValueKind Kind { get; init; }

    public string? StringValue { get; init; }

    public long? NumberValue { get; init; }

    public List<string>? MultiStringValue { get; init; }

    public string? BinaryValueBase64 { get; init; }

    public static RegistryValueSnapshot Capture(
        RegistryHiveKind hive,
        string keyPath,
        string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentNullException.ThrowIfNull(valueName);

        RegistryKey baseKey = GetBaseKey(hive);
        using RegistryKey? key = baseKey.OpenSubKey(keyPath, writable: false);
        bool existed = key is not null &&
            key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase);

        if (!existed)
        {
            return new RegistryValueSnapshot
            {
                Hive = hive,
                KeyPath = keyPath,
                ValueName = valueName,
                Existed = false,
                Kind = RegistryValueKind.Unknown,
            };
        }

        object? data = key!.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        RegistryValueKind kind = key.GetValueKind(valueName);
        var snapshot = new RegistryValueSnapshot
        {
            Hive = hive,
            KeyPath = keyPath,
            ValueName = valueName,
            Existed = true,
            Kind = kind,
        };

        return kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString =>
                snapshot with { StringValue = data as string ?? string.Empty },
            RegistryValueKind.DWord or RegistryValueKind.QWord =>
                snapshot with { NumberValue = Convert.ToInt64(data, CultureInfo.InvariantCulture) },
            RegistryValueKind.MultiString =>
                snapshot with { MultiStringValue = (data as string[])?.ToList() ?? [] },
            RegistryValueKind.Binary =>
                snapshot with { BinaryValueBase64 = Convert.ToBase64String(data as byte[] ?? []) },
            _ => throw new NotSupportedException(
                $"Registry value '{hive}\\{keyPath}\\{valueName}' has unsupported kind {kind}."),
        };
    }

    /// <summary>Restores the captured value. Returns a short human-readable action.</summary>
    public string Restore()
    {
        RegistryKey baseKey = GetBaseKey(Hive);

        if (!Existed)
        {
            using RegistryKey? key = baseKey.OpenSubKey(KeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return $"deleted {Hive}\\{KeyPath}\\{ValueName}";
        }

        using RegistryKey writable = baseKey.CreateSubKey(KeyPath, writable: true)
            ?? throw new InvalidOperationException($"Cannot open registry key {Hive}\\{KeyPath} for writing.");
        writable.SetValue(ValueName, RestoreData(), Kind);
        return $"restored {Hive}\\{KeyPath}\\{ValueName} ({Kind})";
    }

    private object RestoreData() => Kind switch
    {
        RegistryValueKind.String or RegistryValueKind.ExpandString => StringValue ?? string.Empty,
        RegistryValueKind.DWord => unchecked((int)(NumberValue ?? 0)),
        RegistryValueKind.QWord => NumberValue ?? 0,
        RegistryValueKind.MultiString => MultiStringValue?.ToArray() ?? [],
        RegistryValueKind.Binary => Convert.FromBase64String(BinaryValueBase64 ?? string.Empty),
        _ => throw new NotSupportedException($"Cannot restore registry value kind {Kind}."),
    };

    private static RegistryKey GetBaseKey(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.CurrentUser => Registry.CurrentUser,
        RegistryHiveKind.LocalMachine => Registry.LocalMachine,
        RegistryHiveKind.ClassesRoot => Registry.ClassesRoot,
        RegistryHiveKind.Users => Registry.Users,
        RegistryHiveKind.CurrentConfig => Registry.CurrentConfig,
        _ => throw new ArgumentOutOfRangeException(nameof(hive), hive, "Unknown registry hive."),
    };
}
