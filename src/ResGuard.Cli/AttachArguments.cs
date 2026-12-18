using System.Globalization;
using ResGuard.Core.Jobs;

namespace ResGuard.Cli;

/// <summary>Parsed command line for <c>resguard attach &lt;pid&gt;</c>.</summary>
internal sealed class AttachArguments
{
    public int? ProcessId { get; private set; }

    public List<int>? Cores { get; private set; }

    public int? CoreCount { get; private set; }

    public double? CpuPercent { get; private set; }

    public ulong? RamMegabytes { get; private set; }

    public bool KillOnClose { get; private set; }

    public JobPriority? Priority { get; private set; }

    public bool ShowHelp { get; private set; }

    public IReadOnlyList<int> CoreIndices
    {
        get
        {
            if (Cores is not null)
            {
                return Cores;
            }

            return CoreCount is int count
                ? Enumerable.Range(0, count).ToList()
                : Array.Empty<int>();
        }
    }

    public static AttachArguments Parse(string[] args)
    {
        var parsed = new AttachArguments();
        int index = 0;
        while (index < args.Length)
        {
            string argument = args[index];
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
                    parsed.Cores = LaunchArguments.ParseCoreList(Value());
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
                case "--priority":
                    parsed.Priority = JobPriorityMap.Parse(Value());
                    break;
                case "--help" or "-h":
                    parsed.ShowHelp = true;
                    break;
                default:
                    if (name.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"Unknown option '{name}'.");
                    }

                    if (parsed.ProcessId is not null)
                    {
                        throw new ArgumentException("Only one PID is accepted.");
                    }

                    parsed.ProcessId = ParseInt(argument, "PID");
                    break;
            }

            index++;
        }

        if (parsed.Cores is not null && parsed.CoreCount is not null)
        {
            throw new ArgumentException("Options '--cores' and '--core-count' are mutually exclusive.");
        }

        return parsed;
    }

    private static int ParseInt(string text, string field)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ArgumentException($"'{field}' expects an integer, got '{text}'.");
    }

    private static ulong ParseULong(string text, string field)
    {
        return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value)
            ? value
            : throw new ArgumentException($"'{field}' expects a non-negative integer, got '{text}'.");
    }

    private static double ParseDouble(string text, string field)
    {
        string normalized = text.Contains('.') ? text : text.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : throw new ArgumentException($"'{field}' expects a number, got '{text}'.");
    }
}
