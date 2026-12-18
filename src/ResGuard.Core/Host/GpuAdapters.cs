using System.Runtime.InteropServices;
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
    ulong DedicatedVideoMemoryBytes)
{
    public string MemoryLabel => DedicatedVideoMemoryBytes == 0
        ? "?"
        : (DedicatedVideoMemoryBytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " GB";
}

/// <summary>
/// Enumerates display adapters through EnumDisplayDevicesW and reads dedicated VRAM
/// from the display class registry key to tell integrated and discrete GPUs apart.
/// </summary>
public static class GpuAdapters
{
    private const string DisplayClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private const uint DisplayDeviceAttachedToDesktop = 0x0000_0001;
    private const ulong DiscreteMemoryThreshold = 1024UL * 1024 * 1024;

    public static IReadOnlyList<GpuAdapter> Enumerate()
    {
        List<(string Description, ulong Memory)> registry = ReadRegistryAdapters();
        var names = new List<string>();
        foreach ((string description, _) in registry)
        {
            if (!string.IsNullOrWhiteSpace(description) &&
                !names.Contains(description, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(description);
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
            ulong memory = MatchMemory(name, registry);
            GpuAdapterClass adapterClass = memory > 0
                ? memory >= DiscreteMemoryThreshold ? GpuAdapterClass.Discrete : GpuAdapterClass.Integrated
                : Classify(name);
            return new GpuAdapter(name, adapterClass, memory);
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

    private static ulong MatchMemory(string name, List<(string Description, ulong Memory)> registry)
    {
        foreach ((string description, ulong memory) in registry)
        {
            if (description.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(description, StringComparison.OrdinalIgnoreCase))
            {
                return memory;
            }
        }

        return 0;
    }

    private static List<(string Description, ulong Memory)> ReadRegistryAdapters()
    {
        var result = new List<(string, ulong)>();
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
                result.Add((description, memory));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Missing registry access only removes the memory hint; name classification still works.
        }

        return result;
    }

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
