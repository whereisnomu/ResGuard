using Microsoft.Win32;

namespace ResGuard.Core.Host;

/// <summary>Cheap Windows system facts without WMI.</summary>
public static class SystemInfo
{
    /// <summary>Marketing CPU name from the registry, e.g. "AMD Ryzen 9 8945HX with Radeon Graphics".</summary>
    public static string? GetProcessorName()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim();
    }

    /// <summary>Memory available to this process in MiB (physical or container/job limit).</summary>
    public static ulong GetTotalRamMegabytes()
    {
        long bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return bytes <= 0 ? 0 : (ulong)(bytes / (1024 * 1024));
    }
}
