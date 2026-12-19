using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Host;

/// <summary>Physical memory and current load from GlobalMemoryStatusEx.</summary>
public sealed record MemoryStatus(ulong TotalBytes, ulong AvailableBytes, uint LoadPercent)
{
    public ulong TotalMegabytes => TotalBytes / (1024 * 1024);

    public ulong AvailableMegabytes => AvailableBytes / (1024 * 1024);

    public static MemoryStatus Query()
    {
        var status = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalMemoryStatusEx failed.");
        }

        return new MemoryStatus(status.TotalPhys, status.AvailPhys, status.MemoryLoad);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        internal uint Length;
        internal uint MemoryLoad;
        internal ulong TotalPhys;
        internal ulong AvailPhys;
        internal ulong TotalPageFile;
        internal ulong AvailPageFile;
        internal ulong TotalVirtual;
        internal ulong AvailVirtual;
        internal ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
