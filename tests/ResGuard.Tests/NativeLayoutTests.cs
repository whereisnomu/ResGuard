using System.Runtime.InteropServices;
using ResGuard.Core.Jobs;

namespace ResGuard.Tests;

internal static class NativeLayoutTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("layout: extended limit information matches the Windows x64 ABI", () =>
        {
            Assert.Equal(8, IntPtr.Size, "Layout assertions target x64.");
            Assert.Equal(64, Marshal.SizeOf<JOBOBJECT_BASIC_LIMIT_INFORMATION>());
            Assert.Equal(48, Marshal.SizeOf<IO_COUNTERS>());
            Assert.Equal(144, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
            Assert.Equal(
                120,
                Marshal.OffsetOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(
                    nameof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION.JobMemoryLimit)).ToInt32());
        });

        runner.Run("layout: CPU rate control information is two DWORDs", () =>
        {
            Assert.Equal(8, Marshal.SizeOf<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>());
            Assert.Equal(
                0,
                Marshal.OffsetOf<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>(
                    nameof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION.ControlFlags)).ToInt32());
            Assert.Equal(
                4,
                Marshal.OffsetOf<JOBOBJECT_CPU_RATE_CONTROL_INFORMATION>(
                    nameof(JOBOBJECT_CPU_RATE_CONTROL_INFORMATION.CpuRate)).ToInt32());
        });

        runner.Run("layout: STARTUPINFO and PROCESS_INFORMATION match the Windows x64 ABI", () =>
        {
            Assert.Equal(104, Marshal.SizeOf<STARTUPINFO>());
            Assert.Equal(24, Marshal.SizeOf<PROCESS_INFORMATION>());
        });
    }
}
