namespace ResGuard.Cli;

internal static class CliApplication
{
    internal static string Version { get; } = typeof(CliApplication).Assembly.GetName().Version is { } version
        ? $"{version.Major}.{version.Minor}.{version.Build}"
        : "1.0.0";

    public static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return 0;
        }

        return args[0] switch
        {
            "help" or "-h" or "--help" => PrintHelpAndReturn(),
            "version" or "--version" => PrintVersionAndReturn(),
            "calibrate" => CalibrateCommand.Run(args[1..]),
            "hardware" => HardwareCommand.Run(args[1..]),
            "presets" => PresetsCommand.Run(args[1..]),
            "attach" => AttachCommand.Run(args[1..]),
            "launch" => LaunchCommand.Run(args[1..]),
            _ => LaunchCommand.Run(args),
        };
    }

    public static void PrintHelp()
    {
        Console.WriteLine($"ResGuard {Version} - Windows resource governor (Stage 1)");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  resguard launch <exe> [options] [-- <target arguments>]");
        Console.WriteLine("  resguard attach <pid> [options]");
        Console.WriteLine("  resguard <exe> [options] [-- <target arguments>]");
        Console.WriteLine("  resguard calibrate [--preset-file <path>]");
        Console.WriteLine("  resguard hardware [--json]");
        Console.WriteLine("  resguard presets list|show <name>|match <cpu> [--preset-file <path>]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --cores <list>        Explicit logical CPUs, e.g. 0,2,4 or 0-3");
        Console.WriteLine("  --core-count <n>      Use the first n logical CPUs (mutually exclusive with --cores)");
        Console.WriteLine("  --cpu-percent <p>     CPU hard cap, percent of selected cores: 0 < p <= 100");
        Console.WriteLine("  --ram-mb <mb>         Job memory limit in MiB (minimum 512)");
        Console.WriteLine("  --kill-on-close       Terminate the governed tree when the launcher closes");
        Console.WriteLine("  --new-console         Start the target in a new console window");
        Console.WriteLine("  --priority <level>    Job priority: idle, below-normal, normal, above-normal, high");
        Console.WriteLine("  --auto                Apply software-category defaults when no limit is given");
        Console.WriteLine("  --monitor             Launch without CPU/RAM/affinity limits (statistics only)");
        Console.WriteLine("  --process-memory-mb <mb>  Per-process memory limit (minimum 512)");
        Console.WriteLine("  --timeout <seconds>   Stop the governed tree after the timeout");
        Console.WriteLine("  --stats-interval <s>  Print live job statistics every s seconds");
        Console.WriteLine("  --disk-mbps <mb>      Disk bandwidth limit for the target volume");
        Console.WriteLine("  --disk-iops <n>       Disk IOPS limit for the target volume");
        Console.WriteLine("  --dry-run             Validate and print the plan without starting");
        Console.WriteLine("  --json                Machine-readable plan/result lines (JSONL)");
        Console.WriteLine("  --quiet               No human-readable output, exit code only");
        Console.WriteLine("  --working-dir <path>  Target working directory");
        Console.WriteLine("  --preset-file <path>  JSON preset catalog (default: presets.json)");
        Console.WriteLine("  --preset <name>       Apply a named preset; explicit options override it");
        Console.WriteLine("  --perf-preset <name>  Apply a performance tier (potato, low, medium, high, ps2-emulator, retro-game)");
        Console.WriteLine("  --help                Show this help");
        Console.WriteLine();
        Console.WriteLine("Safety floors: CPU is never below 5% of one logical core; RAM is never below 512 MiB.");
        Console.WriteLine("All descendant processes inherit the Job Object. Nested jobs require Windows 8 or newer.");
    }

    private static int PrintHelpAndReturn()
    {
        PrintHelp();
        return 0;
    }

    private static int PrintVersionAndReturn()
    {
        Console.WriteLine($"ResGuard {Version} | https://github.com/whereisnomu");
        return 0;
    }
}
