using System.Diagnostics;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;

namespace ResGuard.Tests;

internal static class AttachTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("attach: governs an owned process and applies priority", () =>
        {
            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                Arguments = "hold --seconds 30",
                UseShellExecute = false,
            })!;

            try
            {
                Thread.Sleep(300);
                using LaunchResult result = ProcessLauncher.Attach(target.Id, new LaunchOptions
                {
                    ExecutablePath = string.Empty,
                    CoreIndices = [0],
                    RamMegabytes = 512,
                    KillOnJobClose = true,
                    Priority = JobPriority.BelowNormal,
                });

                using Process attached = Process.GetProcessById(target.Id);
                Assert.Equal(
                    1UL,
                    unchecked((ulong)attached.ProcessorAffinity.ToInt64()),
                    "The job affinity should be applied to the attached process.");
                Assert.Equal(
                    ProcessPriorityClass.BelowNormal,
                    attached.PriorityClass,
                    "The job priority class should be applied.");

                result.Dispose();
                Assert.True(target.WaitForExit(10_000), "kill-on-close should terminate the attached target.");
            }
            finally
            {
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });
    }
}
