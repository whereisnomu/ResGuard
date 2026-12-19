using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;
using ResGuard.Core.Validation;

namespace ResGuard.Tests;

internal static class LaunchPlanTests
{
    private static string CmdExe => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    public static void Run(TestRunner runner)
    {
        runner.Run("plan: rejects RAM below 512 MB", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, RamMegabytes = 511 }));
        });

        runner.Run("plan: accepts the 512 MB RAM floor", () =>
        {
            LaunchPlan plan = LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, RamMegabytes = 512 });
            Assert.Equal(512L * 1024 * 1024, plan.JobMemoryLimitBytes);
        });

        runner.Run("plan: rejects CPU below 5% of one core", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, CoreIndices = [0], CpuPercent = 4.9 }));
        });

        runner.Run("plan: accepts exactly 5% of one core", () =>
        {
            LaunchPlan plan = LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, CoreIndices = [0], CpuPercent = 5 });
            Assert.True(plan.CpuLimited, "CPU cap should be enabled.");
            Assert.True(plan.CpuRateHundredths >= 1, "CPU rate must be representable.");
        });

        runner.Run("plan: missing executable is rejected", () =>
        {
            Assert.Throws<FileNotFoundException>(() => LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = Path.Combine(Path.GetTempPath(), "resguard-missing.exe") }));
        });

        runner.Run("plan: per-process memory limit uses the same 512 MB floor", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, ProcessMemoryMegabytes = 511 }));
            LaunchPlan plan = LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, ProcessMemoryMegabytes = 512 });
            Assert.Equal(512L * 1024 * 1024, plan.ProcessMemoryLimitBytes);
            Assert.Equal(512L * 1024 * 1024, plan.Limits.ProcessMemoryLimitBytes);
        });

        runner.Run("plan: I/O rate control requires a volume root and a positive limit", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchPlan.Create(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                IoRateControl = new JobIoLimits { MaxBandwidthBytesPerSecond = 1024 },
            }));
            Assert.Throws<ArgumentException>(() => LaunchPlan.Create(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                IoRateControl = new JobIoLimits { VolumeName = @"C:\" },
            }));
            LaunchPlan plan = LaunchPlan.Create(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                IoRateControl = new JobIoLimits
                {
                    VolumeName = @"C:\",
                    MaxBandwidthBytesPerSecond = 5 * 1024 * 1024,
                },
            });
            Assert.Equal(5L * 1024 * 1024, plan.Limits.IoRateControl!.MaxBandwidthBytesPerSecond);
        });

        runner.Run("plan: affinity and rate are derived from the selected cores", () =>
        {
            int total = Environment.ProcessorCount;
            int[] cores = total >= 2 ? [0, 1] : [0];
            LaunchPlan plan = LaunchPlan.Create(
                new LaunchOptions { ExecutablePath = CmdExe, CoreIndices = cores, CpuPercent = 100 });

            ulong expectedMask = 0;
            foreach (int core in cores)
            {
                expectedMask |= 1UL << core;
            }

            Assert.Equal(expectedMask, plan.Limits.AffinityMask.ToUInt64());
            Assert.Equal(LimitPolicy.ToWindowsCpuRate(100, cores.Length, total), plan.CpuRateHundredths);
            Assert.Equal(cores.Length, plan.SelectedCoreCount);
            Assert.True(plan.AffinityRestricted, "Affinity should be restricted.");
        });
    }
}
