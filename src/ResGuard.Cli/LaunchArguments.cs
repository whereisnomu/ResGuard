using System.Globalization;
using ResGuard.Core.Jobs;

namespace ResGuard.Cli;

/// <summary>Parsed command line for <c>resguard launch</c>.</summary>
internal sealed class LaunchArguments
{
    public string? ExecutablePath { get; private set; }

    public List<string> TargetArguments { get; } = [];

    public List<int>? Cores { get; private set; }

    public int? CoreCount { get; private set; }

    public double? CpuPercent { get; private set; }

    public ulong? RamMegabytes { get; private set; }

    public bool KillOnClose { get; private set; }

    public bool NewConsole { get; private set; }

    public JobPriority? Priority { get; private set; }

    public bool Auto { get; private set; }

    public bool DryRun { get; private set; }

    public bool Monitor { get; private set; }

    public bool Json { get; private set; }

    public bool Quiet { get; private set; }

    public int? TimeoutSeconds { get; private set; }

    public ulong? ProcessMemoryMegabytes { get; private set; }

    public int? StatsIntervalSeconds { get; private set; }

    public ulong? DiskMegabytesPerSecond { get; private set; }

    public ulong? DiskIops { get; private set; }

    public string? WorkingDirectory { get; private set; }

    public string? PresetFile { get; private set; }

    public string? PresetName { get; private set; }

    public string? PerformancePresetName { get; private set; }

    public bool ShowHelp { get; private set; }

    public static LaunchArguments Parse(string[] args)
    {
        var parsed = new LaunchArguments();
        int index = 0;

        while (index < args.Length)
        {
            string argument = args[index];
            if (argument == "--")
            {
                for (index++; index < args.Length; index++)
                {
                    parsed.TargetArguments.Add(args[index]);
                }

                break;
            }

            string name = argument;
            string? inlineValue = null;
            if (argument.StartsWith("--", StringComparison.Ordinal))
            {
                int equals = argument.IndexOf('=');
                if (equals > 2)
                {
                    name = argument[..equals];
                    inlineValue = argument[(equals + 1)..];
                }
            }

            string Value()
            {
                if (inlineValue is not null)
                {
                    return inlineValue;
                }

                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException($"Option '{name}' requires a value.");
                }

                index++;
                return args[index];
            }

            switch (name)
            {
                case "--cores":
                    parsed.Cores = ParseCoreList(Value());
                    break;
                case "--core-count":
                    parsed.CoreCount = ParseInt(Value(), name);
                    break;
                case "--cpu-percent":
                    parsed.CpuPercent = ParseDouble(Value(), name);
                    break;
                case "--ram-mb":
                    parsed.RamMegabytes = ParseULong(Value(), name);
                    break;
                case "--kill-on-close":
                    parsed.KillOnClose = true;
                    break;
                case "--new-console":
                    parsed.NewConsole = true;
                    break;
                case "--priority":
                    parsed.Priority = JobPriorityMap.Parse(Value());
                    break;
                case "--auto":
                    parsed.Auto = true;
                    break;
                case "--dry-run":
                    parsed.DryRun = true;
                    break;
                case "--monitor":
                    parsed.Monitor = true;
                    break;
                case "--json":
                    parsed.Json = true;
                    break;
                case "--quiet":
                    parsed.Quiet = true;
                    break;
                case "--timeout":
                    parsed.TimeoutSeconds = ParseInt(Value(), name);
                    break;
                case "--process-memory-mb":
                    parsed.ProcessMemoryMegabytes = ParseULong(Value(), name);
                    break;
                case "--stats-interval":
                    parsed.StatsIntervalSeconds = ParseInt(Value(), name);
                    break;
                case "--disk-mbps":
                    parsed.DiskMegabytesPerSecond = ParseULong(Value(), name);
                    break;
                case "--disk-iops":
                    parsed.DiskIops = ParseULong(Value(), name);
                    break;
                case "--working-dir":
                    parsed.WorkingDirectory = Value();
                    break;
                case "--preset-file":
                    parsed.PresetFile = Value();
                    break;
                case "--preset":
                    parsed.PresetName = Value();
                    break;
                case "--perf-preset":
                    parsed.PerformancePresetName = Value();
                    break;
                case "--help" or "-h":
                    parsed.ShowHelp = true;
                    break;
                default:
                    if (name.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"Unknown option '{name}'.");
                    }

                    if (parsed.ExecutablePath is not null)
                    {
                        throw new ArgumentException(
                            "Only one executable path is accepted. Put target arguments after '--'.");
                    }

                    parsed.ExecutablePath = argument;
                    break;
            }

            index++;
        }

        if (parsed.Cores is not null && parsed.CoreCount is not null)
        {
            throw new ArgumentException("Options '--cores' and '--core-count' are mutually exclusive.");
        }

        if (parsed.PresetFile is not null && parsed.PresetName is null)
        {
            throw new ArgumentException("Option '--preset-file' requires '--preset'.");
        }

        if (parsed.TimeoutSeconds is <= 0)
        {
            throw new ArgumentException("Option '--timeout' must be a positive number of seconds.");
        }

        if (parsed.StatsIntervalSeconds is <= 0)
        {
            throw new ArgumentException("Option '--stats-interval' must be a positive number of seconds.");
        }

        if (parsed.DiskMegabytesPerSecond is 0 || parsed.DiskIops is 0)
        {
            throw new ArgumentException("Disk limits must be positive.");
        }

        return parsed;
    }

    internal static List<int> ParseCoreList(string text)
    {
        var cores = new SortedSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash > 0)
            {
                int start = ParseInt(part[..dash], "--cores");
                int end = ParseInt(part[(dash + 1)..], "--cores");
                if (start > end)
                {
                    throw new ArgumentException($"Invalid core range '{part}'.");
                }

                for (int core = start; core <= end; core++)
                {
                    cores.Add(core);
                }
            }
            else
            {
                cores.Add(ParseInt(part, "--cores"));
            }
        }

        if (cores.Count == 0)
        {
            throw new ArgumentException("Core list must not be empty.");
        }

        if (cores.Min < 0)
        {
            throw new ArgumentException("Core indices must be non-negative.");
        }

        return cores.ToList();
    }

    private static int ParseInt(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            throw new ArgumentException($"Option '{option}' expects an integer, got '{text}'.");
        }

        return value;
    }

    private static ulong ParseULong(string text, string option)
    {
        if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value))
        {
            throw new ArgumentException($"Option '{option}' expects a non-negative integer, got '{text}'.");
        }

        return value;
    }

    private static double ParseDouble(string text, string option)
    {
        string normalized = text.Contains('.') ? text : text.Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            throw new ArgumentException($"Option '{option}' expects a number, got '{text}'.");
        }

        return value;
    }
}
