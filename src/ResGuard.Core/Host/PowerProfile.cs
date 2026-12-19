using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ResGuard.Core.Host;

/// <summary>Active Windows power scheme and battery presence.</summary>
public sealed record PowerProfile(string SchemeGuid, string SchemeName, bool HasBattery, bool OnAcPower)
{
    public const string HighPerformanceGuid = "8C5E7FDA-E8BF-4A96-9A85-A6E23A8C635C";
    public const string BalancedGuid = "381B4222-F694-41F0-9685-FF5BB260DF2E";
    public const string PowerSaverGuid = "A1841308-3541-4FAB-BC81-F71556F20B4A";

    public bool IsPowerSaver =>
        string.Equals(SchemeGuid, PowerSaverGuid, StringComparison.OrdinalIgnoreCase);

    public static PowerProfile Detect()
    {
        string? guid = null;
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
            guid = key?.GetValue("ActivePowerScheme") as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // The scheme is informational; a missing value must not break launch.
        }

        var status = new SYSTEM_POWER_STATUS();
        bool ok = GetSystemPowerStatus(ref status);
        bool hasBattery = ok && status.BatteryFlag != 128 && status.BatteryFlag != 255;
        bool onAc = !ok || status.ACLineStatus == 1;

        return new PowerProfile(
            guid?.ToUpperInvariant() ?? "UNKNOWN",
            NameFor(guid),
            hasBattery,
            onAc);
    }

    public static string NameFor(string? schemeId) => schemeId?.ToUpperInvariant() switch
    {
        HighPerformanceGuid => "High performance",
        BalancedGuid => "Balanced",
        PowerSaverGuid => "Power saver",
        null or "" => "unknown",
        _ => schemeId!,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        internal byte ACLineStatus;
        internal byte BatteryFlag;
        internal byte BatteryLifePercent;
        internal byte SystemStatusFlag;
        internal uint BatteryLifeTime;
        internal uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(ref SYSTEM_POWER_STATUS lpSystemPowerStatus);
}
