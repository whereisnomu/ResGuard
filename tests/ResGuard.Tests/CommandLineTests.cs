using ResGuard.Cli;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;

namespace ResGuard.Tests;

internal static class CommandLineTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("cli: parses launch options and target arguments", () =>
        {
            LaunchArguments parsed = LaunchArguments.Parse(
            [
                @"C:\Windows\System32\notepad.exe",
                "--cores", "0-2,4",
                "--cpu-percent", "25",
                "--ram-mb=1024",
                "--kill-on-close",
                "--", "-foo", "bar baz",
            ]);

            Assert.Equal(@"C:\Windows\System32\notepad.exe", parsed.ExecutablePath);
            Assert.Equal("0,1,2,4", string.Join(',', parsed.Cores!));
            Assert.Equal(25.0, parsed.CpuPercent!.Value);
            Assert.Equal(1024UL, parsed.RamMegabytes!.Value);
            Assert.True(parsed.KillOnClose, "kill-on-close should be set.");
            Assert.Equal("-foo|bar baz", string.Join('|', parsed.TargetArguments));
        });

        runner.Run("cli: accepts a comma decimal separator", () =>
        {
            LaunchArguments parsed = LaunchArguments.Parse([@"C:\x.exe", "--cpu-percent", "12,5"]);
            Assert.Equal(12.5, parsed.CpuPercent!.Value);
        });

        runner.Run("cli: parses --auto and priority", () =>
        {
            LaunchArguments parsed = LaunchArguments.Parse(
                [@"C:\x.exe", "--auto", "--priority", "below-normal"]);
            Assert.True(parsed.Auto, "--auto should be set.");
            Assert.Equal(ResGuard.Core.Jobs.JobPriority.BelowNormal, parsed.Priority!.Value);
        });

        runner.Run("cli: rejects unknown options", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse([@"C:\x.exe", "--bogus"]));
        });

        runner.Run("cli: rejects cores together with core-count", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse(
                [@"C:\x.exe", "--cores", "0", "--core-count", "1"]));
        });

        runner.Run("cli: rejects preset-file without preset", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse(
                [@"C:\x.exe", "--preset-file", "presets.json"]));
        });

        runner.Run("cli: rejects a second executable path", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse([@"C:\a.exe", @"C:\b.exe"]));
        });

        runner.Run("cli: parses automation flags", () =>
        {
            LaunchArguments parsed = LaunchArguments.Parse(
            [
                @"C:\x.exe", "--dry-run", "--monitor", "--json", "--quiet",
                "--timeout", "30", "--process-memory-mb", "768", "--stats-interval", "2",
                "--perf-preset", "potato",
            ]);

            Assert.True(parsed.DryRun && parsed.Monitor && parsed.Json && parsed.Quiet, "Boolean flags should be set.");
            Assert.Equal("potato", parsed.PerformancePresetName);
            Assert.Equal(30, parsed.TimeoutSeconds!.Value);
            Assert.Equal(768UL, parsed.ProcessMemoryMegabytes!.Value);
            Assert.Equal(2, parsed.StatsIntervalSeconds!.Value);
        });

        runner.Run("cli: rejects non-positive timeout and stats interval", () =>
        {
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse([@"C:\x.exe", "--timeout", "0"]));
            Assert.Throws<ArgumentException>(() => LaunchArguments.Parse([@"C:\x.exe", "--stats-interval", "0"]));
        });

        runner.Run("gui: shortcut arguments mirror the plan", () =>
        {
            LaunchPlan plan = LaunchPlan.Create(new LaunchOptions
            {
                ExecutablePath = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                CoreIndices = [0],
                CpuPercent = 50,
                RamMegabytes = 1024,
                KillOnJobClose = true,
                Priority = JobPriority.BelowNormal,
            });

            string command = ShortcutCommand.Build(plan);
            Assert.True(command.StartsWith("--launch ", StringComparison.Ordinal), "Command starts with --launch.");
            Assert.True(command.Contains("--cores 0", StringComparison.Ordinal), "Cores are included.");
            Assert.True(command.Contains("--cpu-percent 50", StringComparison.Ordinal), "CPU is included.");
            Assert.True(command.Contains("--ram-mb 1024", StringComparison.Ordinal), "RAM is included.");
            Assert.True(command.Contains("--kill-on-close", StringComparison.Ordinal), "Kill-on-close is included.");
            Assert.True(command.Contains("--priority below-normal", StringComparison.Ordinal), "Priority is included.");
        });

        runner.Run("cli: core list formatting compresses ranges", () =>
        {
            Assert.Equal("0-3, 8, 10", OutputFormat.CoreList([0, 1, 2, 3, 8, 10]));
            Assert.Equal("5", OutputFormat.CoreList([5]));
            Assert.Equal(string.Empty, OutputFormat.CoreList([]));
            Assert.Equal("0, 2", OutputFormat.CoreList([0, 2]));
            Assert.Equal("0-2", OutputFormat.CoreList([2, 0, 1]));
        });

        runner.Run("cli: parses attach arguments", () =>
        {
            AttachArguments parsed = AttachArguments.Parse(
            [
                "1234", "--cores", "0-1", "--cpu-percent", "50", "--ram-mb", "1024",
                "--priority", "below-normal", "--kill-on-close",
            ]);

            Assert.Equal(1234, parsed.ProcessId!.Value);
            Assert.Equal("0,1", string.Join(',', parsed.CoreIndices));
            Assert.Equal(50.0, parsed.CpuPercent!.Value);
            Assert.Equal(1024UL, parsed.RamMegabytes!.Value);
            Assert.Equal(JobPriority.BelowNormal, parsed.Priority!.Value);
            Assert.True(parsed.KillOnClose, "kill-on-close should be set.");
        });

        runner.Run("cli: attach rejects conflicting or invalid input", () =>
        {
            Assert.Throws<ArgumentException>(() => AttachArguments.Parse(["1", "2"]));
            Assert.Throws<ArgumentException>(() => AttachArguments.Parse(["1", "--cores", "0", "--core-count", "1"]));
            Assert.Throws<ArgumentException>(() => AttachArguments.Parse(["abc"]));
            Assert.Throws<ArgumentException>(() => AttachArguments.Parse(["1", "--ram-mb"]));
        });
    }
}
