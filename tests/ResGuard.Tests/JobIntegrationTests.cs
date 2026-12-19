using System.Diagnostics;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;

namespace ResGuard.Tests;

internal static class JobIntegrationTests
{
    private static string CmdExe => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static string SelfExe => Environment.ProcessPath
        ?? throw new InvalidOperationException("The test executable path is unavailable.");

    public static void Run(TestRunner runner)
    {
        runner.Run("job: launches a process and propagates the exit code", () =>
        {
            using LaunchResult result = ProcessLauncher.Start(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                Arguments = ["/d", "/c", "exit", "42"],
                CoreIndices = [0],
                RamMegabytes = 512,
                KillOnJobClose = true,
            });

            Assert.True(result.Job.GetProcessIds().Contains(result.ProcessId), "The job should list the target process.");
            Assert.True(result.JobMemoryLimitBytes > 0, "The job memory limit should be recorded.");
            Assert.True(result.WaitForExit(TimeSpan.FromSeconds(30)), "cmd.exe did not exit in time.");
            Assert.Equal(42, result.ExitCode);
        });

        runner.Run("job: kill-on-close terminates the governed process", () =>
        {
            LaunchResult result = ProcessLauncher.Start(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                Arguments = ["/d", "/c", "ping", "-n", "60", "127.0.0.1"],
                CoreIndices = [0],
                RamMegabytes = 512,
                KillOnJobClose = true,
            });

            int pid = result.ProcessId;
            try
            {
                Assert.True(!result.HasExited, "The target should still be running.");
            }
            finally
            {
                result.Dispose();
            }

            Assert.True(WaitForProcessGone(pid, TimeSpan.FromSeconds(10)), "kill-on-close did not terminate the target.");
        });

        runner.Run("job: target survives when kill-on-close is disabled", () =>
        {
            LaunchResult result = ProcessLauncher.Start(new LaunchOptions
            {
                ExecutablePath = CmdExe,
                Arguments = ["/d", "/c", "ping", "-n", "30", "127.0.0.1"],
                CoreIndices = [0],
                RamMegabytes = 512,
                KillOnJobClose = false,
            });

            int pid = result.ProcessId;
            result.Dispose();
            try
            {
                using Process process = Process.GetProcessById(pid);
                Assert.True(!process.HasExited, "The target should survive when kill-on-close is disabled.");
            }
            finally
            {
                KillIfAlive(pid);
            }
        });

        runner.Run("job: affinity is applied to the target", () =>
        {
            string report = Path.Combine(Path.GetTempPath(), $"resguard-affinity-{Guid.NewGuid():N}.txt");
            try
            {
                int[] cores = Environment.ProcessorCount >= 2 ? [0, 1] : [0];
                using LaunchResult result = ProcessLauncher.Start(new LaunchOptions
                {
                    ExecutablePath = SelfExe,
                    Arguments = ["report", "--file", report],
                    CoreIndices = cores,
                    RamMegabytes = 512,
                    KillOnJobClose = true,
                });

                Assert.True(result.WaitForExit(TimeSpan.FromSeconds(30)), "The report fixture did not exit in time.");
                Assert.Equal(0, result.ExitCode);

                ulong expectedMask = 0;
                foreach (int core in cores)
                {
                    expectedMask |= 1UL << core;
                }

                string text = File.ReadAllText(report);
                Assert.True(
                    text.Contains($"affinity=0x{expectedMask:X}", StringComparison.OrdinalIgnoreCase),
                    $"Expected affinity 0x{expectedMask:X}. Report: {text}");
            }
            finally
            {
                File.Delete(report);
            }
        });

        runner.Run("job: memory limit rejects an oversized allocation", () =>
        {
            using LaunchResult result = ProcessLauncher.Start(new LaunchOptions
            {
                ExecutablePath = SelfExe,
                Arguments = ["allocate", "--mb", "1024", "--seconds", "1"],
                CoreIndices = [0],
                RamMegabytes = 512,
                KillOnJobClose = true,
            });

            Assert.True(result.WaitForExit(TimeSpan.FromSeconds(60)), "The allocation fixture did not exit in time.");
            Assert.Equal(3, result.ExitCode, "Expected the fixture to report the job memory limit.");
        });

        runner.Run("job: I/O rate control is accepted for a governed process", () =>
        {
            // Microsoft marks SetIoRateControlInformationJobObject unsupported since
            // Windows 10 1607. The call succeeds but is not enforced; this test verifies
            // the API path does not break the launch and the workload completes.
            string file = Path.Combine(Path.GetTempPath(), $"resguard-io-{Guid.NewGuid():N}.bin");
            try
            {
                var stopwatch = Stopwatch.StartNew();
                using LaunchResult result = ProcessLauncher.Start(new LaunchOptions
                {
                    ExecutablePath = Environment.ProcessPath!,
                    Arguments = ["io", "--mb", "8", "--file", file],
                    IoRateControl = new JobIoLimits
                    {
                        MaxBandwidthBytesPerSecond = 5 * 1024 * 1024,
                        VolumeName = Path.GetPathRoot(file)!,
                    },
                    KillOnJobClose = true,
                });

                Assert.True(result.WaitForExit(TimeSpan.FromSeconds(120)), "The I/O fixture did not exit in time.");
                stopwatch.Stop();
                Assert.Equal(0, result.ExitCode);
                Assert.True(File.Exists(file), "The fixture should create the file.");
                Console.WriteLine($"      I/O rate control accepted; 8 MB finished in {stopwatch.ElapsedMilliseconds} ms (not throttled by Windows)");
            }
            finally
            {
                File.Delete(file);
            }
        });
    }

    private static bool WaitForProcessGone(int pid, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                if (process.HasExited)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                return true;
            }

            Thread.Sleep(50);
        }

        return false;
    }

    private static void KillIfAlive(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }
}
