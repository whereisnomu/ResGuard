using ResGuard.Core.Launch;
using ResGuard.Core.Software;

namespace ResGuard.Cli;

internal static class AttachCommand
{
    public static int Run(string[] args)
    {
        AttachArguments parsed = AttachArguments.Parse(args);
        if (parsed.ShowHelp)
        {
            PrintHelp();
            return 0;
        }

        if (parsed.ProcessId is not int processId)
        {
            throw new ArgumentException("PID is required.");
        }

        var options = new LaunchOptions
        {
            ExecutablePath = string.Empty,
            CoreIndices = parsed.CoreIndices,
            CpuPercent = parsed.CpuPercent,
            RamMegabytes = parsed.RamMegabytes,
            KillOnJobClose = parsed.KillOnClose,
            Priority = parsed.Priority,
        };

        using LaunchResult result = ProcessLauncher.Attach(processId, options);
        LaunchPlan plan = LaunchPlan.Create(options with { ExecutablePath = result.ExecutablePath });

        Console.WriteLine($"Attached to PID {processId}: {result.ExecutablePath}");
        Console.WriteLine($"Detected          : {SoftwareDetector.Detect(result.ExecutablePath).Summary}");
        Console.WriteLine("Only children created after the attach inherit the Job Object.");
        Console.WriteLine();

        LaunchCommand.PrintPlan(plan);
        return LaunchCommand.WaitForExit(result, plan.Limits.KillOnJobClose);
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: resguard attach <pid> [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --cores <list>      Explicit logical CPUs, e.g. 0,2,4 or 0-3");
        Console.WriteLine("  --core-count <n>    Use the first n logical CPUs");
        Console.WriteLine("  --cpu-percent <p>   CPU hard cap, percent of selected cores: 0 < p <= 100");
        Console.WriteLine("  --ram-mb <mb>       Job memory limit in MiB (minimum 512)");
        Console.WriteLine("  --kill-on-close     Terminate the governed tree when the launcher closes");
        Console.WriteLine("  --priority <level>  idle, below-normal, normal, above-normal or high");
        Console.WriteLine("  --help              Show this help");
    }
}
