using System.Diagnostics;
using Microsoft.Win32;
using ResGuard.Core.Launch;
using ResGuard.Core.Watchdog;

namespace ResGuard.Tests;

internal static class WatchdogTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("watchdog: registry snapshot restores the original value", () =>
        {
            string keyPath = $@"Software\ResGuard.Tests\{Guid.NewGuid():N}";
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    key.SetValue("Setting", "original", RegistryValueKind.String);
                }

                RegistryValueSnapshot snapshot = RegistryValueSnapshot.Capture(
                    RegistryHiveKind.CurrentUser, keyPath, "Setting");
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true)!)
                {
                    key.SetValue("Setting", "changed", RegistryValueKind.String);
                }

                snapshot.Restore();
                using RegistryKey restored = Registry.CurrentUser.OpenSubKey(keyPath)!;
                Assert.Equal("original", (string)restored.GetValue("Setting")!);
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
        });

        runner.Run("watchdog: absent registry value is deleted on restore", () =>
        {
            string keyPath = $@"Software\ResGuard.Tests\{Guid.NewGuid():N}";
            try
            {
                RegistryValueSnapshot snapshot = RegistryValueSnapshot.Capture(
                    RegistryHiveKind.CurrentUser, keyPath, "Missing");
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    key.SetValue("Missing", 42, RegistryValueKind.DWord);
                }

                snapshot.Restore();
                using RegistryKey restored = Registry.CurrentUser.OpenSubKey(keyPath)!;
                Assert.True(restored.GetValue("Missing") is null, "The value should have been deleted.");
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            }
        });

        runner.Run("watchdog: journal round-trips and restores captured values", () =>
        {
            string keyPath = $@"Software\ResGuard.Tests\{Guid.NewGuid():N}";
            string journalPath = Path.Combine(Path.GetTempPath(), $"resguard-journal-{Guid.NewGuid():N}.json");
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    key.SetValue("Setting", 7, RegistryValueKind.DWord);
                }

                var journal = new ResourceJournal
                {
                    JobName = "test-job",
                    RegistryValues =
                    [
                        RegistryValueSnapshot.Capture(RegistryHiveKind.CurrentUser, keyPath, "Setting"),
                    ],
                };
                journal.Save(journalPath);

                ResourceJournal loaded = ResourceJournal.Load(journalPath);
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true)!)
                {
                    key.SetValue("Setting", 99, RegistryValueKind.DWord);
                }

                JournalRestoreResult restore = loaded.Restore();
                Assert.Equal(1, restore.Actions.Count);
                Assert.Equal(0, restore.Failures.Count);

                using RegistryKey restored = Registry.CurrentUser.OpenSubKey(keyPath)!;
                Assert.Equal(7, (int)restored.GetValue("Setting")!);
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
                File.Delete(journalPath);
            }
        });

        runner.Run("watchdog: orderly shutdown does not roll back", () =>
        {
            string session = Guid.NewGuid().ToString("N");
            string heartbeatName = $"ResGuard.Test.Heartbeat.{session}";
            string shutdownName = $"ResGuard.Test.Shutdown.{session}";
            string journalPath = Path.Combine(Path.GetTempPath(), $"resguard-journal-{session}.json");
            using var heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, heartbeatName);
            using var shutdown = new EventWaitHandle(false, EventResetMode.ManualReset, shutdownName);
            using var timer = new Timer(_ => shutdown.Set(), null, 300, Timeout.Infinite);
            try
            {
                new ResourceJournal().Save(journalPath);
                WatchdogOutcome outcome = WatchdogRunner.Run(new WatchdogOptions
                {
                    ParentProcessId = Environment.ProcessId,
                    JournalPath = journalPath,
                    HeartbeatEventName = heartbeatName,
                    ShutdownEventName = shutdownName,
                    HeartbeatTimeoutMilliseconds = 5000,
                });

                Assert.True(!outcome.RolledBack, "An orderly shutdown must not roll back.");
                Assert.Equal("shutdown", outcome.Reason);
                Assert.Equal(0, outcome.ExitCode);
            }
            finally
            {
                File.Delete(journalPath);
            }
        });

        runner.Run("watchdog: missed heartbeat triggers a bounded rollback", () =>
        {
            string session = Guid.NewGuid().ToString("N");
            string heartbeatName = $"ResGuard.Test.Heartbeat.{session}";
            string journalPath = Path.Combine(Path.GetTempPath(), $"resguard-journal-{session}.json");
            using var heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, heartbeatName);
            try
            {
                new ResourceJournal().Save(journalPath);
                WatchdogOutcome outcome = WatchdogRunner.Run(new WatchdogOptions
                {
                    ParentProcessId = Environment.ProcessId,
                    JournalPath = journalPath,
                    HeartbeatEventName = heartbeatName,
                    HeartbeatTimeoutMilliseconds = 200,
                });

                Assert.True(outcome.RolledBack, "A missed heartbeat must roll back.");
                Assert.Equal("heartbeat-timeout", outcome.Reason);
                Assert.True(outcome.WithinDeadline, "Rollback should finish within the deadline.");
                Assert.Equal(2, outcome.ExitCode);
            }
            finally
            {
                File.Delete(journalPath);
            }
        });

        runner.Run("watchdog: launcher exit is detected", () =>
        {
            string session = Guid.NewGuid().ToString("N");
            string heartbeatName = $"ResGuard.Test.Heartbeat.{session}";
            string journalPath = Path.Combine(Path.GetTempPath(), $"resguard-journal-{session}.json");
            using var heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, heartbeatName);
            using Process parent = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/d /c ping -n 2 127.0.0.1",
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;

            try
            {
                new ResourceJournal().Save(journalPath);
                WatchdogOutcome outcome = WatchdogRunner.Run(new WatchdogOptions
                {
                    ParentProcessId = parent.Id,
                    JournalPath = journalPath,
                    HeartbeatEventName = heartbeatName,
                    HeartbeatTimeoutMilliseconds = 10_000,
                });

                Assert.True(outcome.RolledBack, "Launcher exit must roll back.");
                Assert.Equal("launcher-exited", outcome.Reason);
            }
            finally
            {
                File.Delete(journalPath);
            }
        });

        runner.Run("watchdog: options have safe defaults", () =>
        {
            var options = new WatchdogOptions { ParentProcessId = 1, JournalPath = "journal.json" };
            Assert.Equal(1000, options.HeartbeatTimeoutMilliseconds);
            Assert.Equal(1000, options.RollbackDeadlineMilliseconds);
            Assert.True(options.TerminateTargetOnRollback, "Terminating the target is the safe default.");
            Assert.True(options.TargetProcessId is null, "The target is optional.");
        });

        runner.Run("watchdog: outcome maps to documented exit codes", () =>
        {
            Assert.Equal(0, new WatchdogOutcome("shutdown", false, TimeSpan.Zero, [], true).ExitCode);
            Assert.Equal(2, new WatchdogOutcome("rollback", true, TimeSpan.Zero, [], true).ExitCode);
            Assert.Equal(3, new WatchdogOutcome("late", true, TimeSpan.Zero, [], false).ExitCode);
        });

        runner.Run("watchdog: rollback terminates the governed job", () =>
        {
            string session = Guid.NewGuid().ToString("N");
            string jobName = $"ResGuard.Test.Job.{session}";
            string heartbeatName = $"ResGuard.Test.Heartbeat.{session}";
            string journalPath = Path.Combine(Path.GetTempPath(), $"resguard-journal-{session}.json");
            using var heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, heartbeatName);
            using LaunchResult target = ProcessLauncher.Start(new LaunchOptions
            {
                ExecutablePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = ["/d", "/c", "ping", "-n", "60", "127.0.0.1"],
                CoreIndices = [0],
                RamMegabytes = 512,
                JobName = jobName,
                KillOnJobClose = false,
            });

            try
            {
                new ResourceJournal
                {
                    JobName = jobName,
                    TargetProcessId = target.ProcessId,
                    TerminateTargetOnRollback = true,
                }.Save(journalPath);

                WatchdogOutcome outcome = WatchdogRunner.Run(new WatchdogOptions
                {
                    ParentProcessId = Environment.ProcessId,
                    TargetProcessId = target.ProcessId,
                    JobName = jobName,
                    JournalPath = journalPath,
                    HeartbeatEventName = heartbeatName,
                    HeartbeatTimeoutMilliseconds = 200,
                });

                Assert.True(outcome.RolledBack, "The watchdog should roll back.");
                Assert.True(WaitForProcessGone(target.ProcessId, TimeSpan.FromSeconds(10)), "The job target should be terminated.");
            }
            finally
            {
                File.Delete(journalPath);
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
}
