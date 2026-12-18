using System.IO;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;

namespace ResGuard.Gui;

/// <summary>
/// Console-free launcher used by generated shortcuts:
/// <c>ResGuard.Gui.exe --launch &lt;exe&gt; --cores 0,1 --cpu-percent 60 --ram-mb 1024</c>.
/// </summary>
internal static class HeadlessLaunch
{
    public static int Run(string[] args)
    {
        try
        {
            LaunchPlan plan = LaunchPlan.Create(Parse(args));
            using LaunchResult result = ProcessLauncher.Start(plan);
            result.WaitForExit();
            return result.ExitCode;
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            IOException or
            Win32Exception or
            NotSupportedException or
            InvalidOperationException or
            UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }
    }

    private static LaunchOptions Parse(string[] args)
    {
        string? executable = null;
        var targetArguments = new List<string>();
        List<int>? cores = null;
        int? coreCount = null;
        double? cpuPercent = null;
        ulong? ramMegabytes = null;
        bool killOnClose = false;
        JobPriority? priority = null;
        string? workingDirectory = null;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--")
            {
                for (index++; index < args.Length; index++)
                {
                    targetArguments.Add(args[index]);
                }

                break;
            }

            switch (argument)
            {
                case "--cores":
                    cores = ParseCoreList(Next(args, ref index));
                    break;
                case "--core-count":
                    coreCount = int.Parse(Next(args, ref index), CultureInfo.InvariantCulture);
                    break;
                case "--cpu-percent":
                    cpuPercent = ParseDouble(Next(args, ref index));
                    break;
                case "--ram-mb":
                    ramMegabytes = ulong.Parse(Next(args, ref index), CultureInfo.InvariantCulture);
                    break;
                case "--kill-on-close":
                    killOnClose = true;
                    break;
                case "--priority":
                    priority = JobPriorityMap.Parse(Next(args, ref index));
                    break;
                case "--working-dir":
                    workingDirectory = Next(args, ref index);
                    break;
                default:
                    if (argument.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException($"Unknown launch option '{argument}'.");
                    }

                    if (executable is not null)
                    {
                        throw new ArgumentException("Only one executable path is accepted; put target arguments after '--'.");
                    }

                    executable = argument;
                    break;
            }
        }

        if (executable is null)
        {
            throw new ArgumentException("Target executable path is required.");
        }

        if (cores is not null && coreCount is not null)
        {
            throw new ArgumentException("--cores and --core-count are mutually exclusive.");
        }

        IReadOnlyList<int> coreIndices;
        if (cores is not null)
        {
            coreIndices = cores;
        }
        else if (coreCount is int count)
        {
            coreIndices = Enumerable.Range(0, count).ToList();
        }
        else
        {
            coreIndices = Array.Empty<int>();
        }

        return new LaunchOptions
        {
            ExecutablePath = executable,
            Arguments = targetArguments,
            CoreIndices = coreIndices,
            CpuPercent = cpuPercent,
            RamMegabytes = ramMegabytes,
            KillOnJobClose = killOnClose,
            WorkingDirectory = workingDirectory,
            Priority = priority,
        };
    }

    private static List<int> ParseCoreList(string text)
    {
        var cores = new SortedSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash > 0)
            {
                int start = int.Parse(part[..dash], CultureInfo.InvariantCulture);
                int end = int.Parse(part[(dash + 1)..], CultureInfo.InvariantCulture);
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
                cores.Add(int.Parse(part, CultureInfo.InvariantCulture));
            }
        }

        if (cores.Count == 0)
        {
            throw new ArgumentException("Core list must not be empty.");
        }

        return cores.ToList();
    }

    private static double ParseDouble(string text)
    {
        string normalized = text.Contains('.') ? text : text.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : throw new ArgumentException($"Expected a number, got '{text}'.");
    }

    private static string Next(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Option '{args[index]}' requires a value.");
        }

        return args[++index];
    }
}
