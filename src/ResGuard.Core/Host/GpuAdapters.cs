using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ResGuard.Core.Host;

public enum GpuAdapterClass
{
    Unknown,
    Integrated,
    Discrete,
}

public sealed record GpuAdapter(
    string Name,
    GpuAdapterClass Class,
    ulong DedicatedVideoMemoryBytes,
    uint? VendorId = null,
    uint? DeviceId = null,
    string? DriverVersion = null)
{
    public string MemoryLabel => DedicatedVideoMemoryBytes == 0
        ? "?"
        : (DedicatedVideoMemoryBytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " GB";

    public string HardwareLabel
    {
        get
        {
            string pci = VendorId is uint vendor && DeviceId is uint device
                ? $"{vendor:X4}:{device:X4}"
                : "?";
            return DriverVersion is null ? pci : $"{pci} | driver {DriverVersion}";
        }
    }
}

/// <summary>
/// Enumerates display adapters through EnumDisplayDevicesW and reads VRAM, PCI IDs and
/// driver version from the display class registry key. The VRAM value distinguishes
/// integrated and discrete GPUs.
/// </summary>
public static class GpuAdapters
{
    private const string DisplayClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private const uint DisplayDeviceAttachedToDesktop = 0x0000_0001;
    private const ulong DiscreteMemoryThreshold = 1024UL * 1024 * 1024;

    public static IReadOnlyList<GpuAdapter> Enumerate()
    {
        List<RegistryAdapter> registry = ReadRegistryAdapters();
        var names = new List<string>();
        foreach (RegistryAdapter entry in registry)
        {
            if (!string.IsNullOrWhiteSpace(entry.Description) &&
                !names.Contains(entry.Description, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(entry.Description);
            }
        }

        // The registry lists every installed adapter, including a discrete GPU that is
        // not driving the desktop. EnumDisplayDevicesW adds active adapters missing there.
        var device = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
        for (uint index = 0; EnumDisplayDevicesW(null, index, ref device, 0); index++)
        {
            if ((device.StateFlags & DisplayDeviceAttachedToDesktop) != 0 &&
                !string.IsNullOrWhiteSpace(device.DeviceString) &&
                !names.Contains(device.DeviceString, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(device.DeviceString);
            }

            device.cb = Marshal.SizeOf<DISPLAY_DEVICEW>();
        }

        return names.Select(name =>
        {
            RegistryAdapter? entry = registry.FirstOrDefault(item =>
                item.Description.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(item.Description, StringComparison.OrdinalIgnoreCase));

            ulong memory = entry?.Memory ?? 0;
            GpuAdapterClass adapterClass = memory > 0
                ? memory >= DiscreteMemoryThreshold ? GpuAdapterClass.Discrete : GpuAdapterClass.Integrated
                : Classify(name);

            return new GpuAdapter(
                name,
                adapterClass,
                memory,
                entry?.VendorId,
                entry?.DeviceId,
                entry?.DriverVersion);
        }).ToList();
    }

    /// <summary>Name-based fallback when the registry has no VRAM information.</summary>
    public static GpuAdapterClass Classify(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string upper = name.ToUpperInvariant();

        if (upper.Contains("NVIDIA") ||
            upper.Contains("GEFORCE") ||
            upper.Contains("RTX") ||
            upper.Contains("GTX") ||
            upper.Contains("QUADRO") ||
            upper.Contains("RADEON RX") ||
            upper.Contains("ARC "))
        {
            return GpuAdapterClass.Discrete;
        }

        if (upper.Contains("INTEL") ||
            upper.Contains("UHD GRAPHICS") ||
            upper.Contains("IRIS") ||
            upper.Contains("VEGA") ||
            upper.Contains("RADEON GRAPHICS") ||
            upper.Contains("RADEON(TM) GRAPHICS"))
        {
            return GpuAdapterClass.Integrated;
        }

        return GpuAdapterClass.Unknown;
    }

    /// <summary>Extracts PCI vendor/device IDs from a PnP device id such as PCI\VEN_10DE&amp;DEV_2860.</summary>
    public static (uint VendorId, uint DeviceId)? ParsePciId(string? matchingDeviceId)
    {
        if (string.IsNullOrWhiteSpace(matchingDeviceId))
        {
            return null;
        }

        Match match = Regex.Match(
            matchingDeviceId,
            @"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        return (
            Convert.ToUInt32(match.Groups[1].Value, 16),
            Convert.ToUInt32(match.Groups[2].Value, 16));
    }

    private static List<RegistryAdapter> ReadRegistryAdapters()
    {
        var result = new List<RegistryAdapter>();
        try
        {
            using RegistryKey? classKey = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            if (classKey is null)
            {
                return result;
            }

            foreach (string subName in classKey.GetSubKeyNames().Where(name => name.Length == 4 && name.All(char.IsDigit)))
            {
                using RegistryKey? key = classKey.OpenSubKey(subName);
                if (key?.GetValue("DriverDesc") is not string description)
                {
                    continue;
                }

                ulong memory = key.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long value when value > 0 => (ulong)value,
                    int value when value > 0 => (uint)value,
                    byte[] bytes when bytes.Length == 8 => BitConverter.ToUInt64(bytes, 0),
                    _ => 0,
                };

                (uint VendorId, uint DeviceId)? pci = ParsePciId(key.GetValue("MatchingDeviceId") as string);
                result.Add(new RegistryAdapter(
                    description,
                    memory,
                    pci?.VendorId,
                    pci?.DeviceId,
                    key.GetValue("DriverVersion") as string));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Missing registry access only removes the hardware hints; name classification still works.
        }

        return result;
    }

    private sealed record RegistryAdapter(
        string Description,
        ulong Memory,
        uint? VendorId,
        uint? DeviceId,
        string? DriverVersion);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICEW
    {
        internal int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string DeviceString;
        internal uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        internal string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(
        string? lpDevice,
        uint iDevNum,
        ref DISPLAY_DEVICEW lpDisplayDevice,
        uint dwFlags);
}
