using System.Runtime.InteropServices;

namespace ResGuard.Core.Calibration;

[StructLayout(LayoutKind.Sequential)]
internal struct GpuBenchmarkResultNative
{
    internal uint Size;
    internal uint VendorId;
    internal uint DeviceId;
    internal uint Reserved;
    internal ulong CopyBandwidthBytesPerSecond;
    internal ulong DedicatedVideoMemoryBytes;
    internal ulong ElapsedNanoseconds;
    internal ulong Reserved2;
}

public sealed record GpuBenchmarkResult(
    double CopyBandwidthGigabytesPerSecond,
    uint VendorId,
    uint DeviceId,
    ulong DedicatedVideoMemoryBytes,
    TimeSpan Elapsed)
{
    public double DedicatedVideoMemoryGigabytes =>
        DedicatedVideoMemoryBytes / (1024.0 * 1024.0 * 1024.0);
}

/// <summary>
/// Calls the native ResGuard.Bench.dll D3D11 copy benchmark. The DLL is optional:
/// a missing library or GPU simply returns null.
/// </summary>
public static class GpuBenchmark
{
    public const string LibraryName = "ResGuard.Bench.dll";
    private const string ExportName = "ResGuardMeasureGpuBandwidth";

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int MeasureDelegate(ref GpuBenchmarkResultNative result);

    public static GpuBenchmarkResult? TryMeasure(string? libraryPath = null)
    {
        string? path = libraryPath ?? FindLibrary();
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        if (!NativeLibrary.TryLoad(path, out IntPtr library))
        {
            return null;
        }

        try
        {
            if (!NativeLibrary.TryGetExport(library, ExportName, out IntPtr export))
            {
                return null;
            }

            var measure = Marshal.GetDelegateForFunctionPointer<MeasureDelegate>(export);
            var native = new GpuBenchmarkResultNative
            {
                Size = (uint)Marshal.SizeOf<GpuBenchmarkResultNative>(),
            };

            if (measure(ref native) != 0 || native.CopyBandwidthBytesPerSecond == 0)
            {
                return null;
            }

            ulong elapsedTicks = native.ElapsedNanoseconds / 100;
            return new GpuBenchmarkResult(
                native.CopyBandwidthBytesPerSecond / 1_000_000_000.0,
                native.VendorId,
                native.DeviceId,
                native.DedicatedVideoMemoryBytes,
                TimeSpan.FromTicks((long)Math.Min(elapsedTicks, long.MaxValue)));
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    public static string? FindLibrary()
    {
        string local = Path.Combine(AppContext.BaseDirectory, LibraryName);
        return File.Exists(local) ? local : null;
    }
}
