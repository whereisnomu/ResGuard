using System.Globalization;
using ResGuard.Core.Host;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;
using ResGuard.Core.Presets;
using ResGuard.Core.Software;

namespace ResGuard.Cli;

internal static class LaunchCommand
{
    public static int Run(string[] args)
    {
        LaunchArguments parsed = LaunchArguments.Parse(args);
        if (parsed.ShowHelp)
        {
            CliApplication.PrintHelp();
            return 0;
        }

        if (parsed.ExecutablePath is null)
        {
            throw new ArgumentException("Target executable path is required.");
        }

        LaunchOptions options = BuildOptions(parsed);
        LaunchPlan plan = LaunchPlan.Create(options);
        SoftwareInfo software = SoftwareDetector.Detect(plan.Options.ExecutablePath);
        Console.WriteLine($"Detected          : {software.Summary}");
        PrintPlan(plan);

        using LaunchResult result = ProcessLauncher.Start(plan);
        Console.WriteLine($"Started target as PID {result.ProcessId}.");
        return WaitForExit(result, plan.Limits.KillOnJobClose);
    }

    internal static int WaitForExit(LaunchResult result, bool killOnJobClose)
    {
        Console.WriteLine(killOnJobClose
            ? "Press Ctrl+C to terminate the governed process tree."
            : "Press Ctrl+C to release the limits and leave the target running.");
        Console.WriteLine();

        using var cancellation = new ConsoleCancellation(result, killOnJobClose);
        result.WaitForExit();
        int exitCode = result.ExitCode;

        PrintSnapshot(result.Snapshot());
        Console.WriteLine($"Target exited with code {exitCode}.");
        return exitCode;
    }

    private static LaunchOptions BuildOptions(LaunchArguments parsed)
    {
        ResourcePreset? preset = null;
        PresetCatalog? catalog = null;
        if (parsed.PresetName is not null)
        {
            string path = parsed.PresetFile ?? "presets.json";
            catalog = PresetStore.Load(path);
            preset = catalog.Find(parsed.PresetName)
                ?? throw new ArgumentException($"Preset '{parsed.PresetName}' was not found in '{path}'.");
        }

        List<int>? cores = parsed.Cores;
        int? coreCount = parsed.CoreCount;
        double? cpuPercent = parsed.CpuPercent;
        ulong? ramMegabytes = parsed.RamMegabytes;

        if (preset is not null)
        {
            double score = catalog!.EstimatedScore(preset)
                ?? throw new ArgumentException(
                    $"Preset '{preset.Name}' has no CPU score. Add a reference value or an explicit range.");

            int processors = Environment.ProcessorCount;
            int presetThreads = Math.Min(preset.Threads ?? processors, processors);
            ulong machineRam = SystemInfo.GetTotalRamMegabytes();
            ulong presetRam = Math.Min(preset.TypicalRamMegabytes ?? machineRam, machineRam);

            PresetRecommendation recommendation = PresetAdvisor.Recommend(
                score,
                Math.Max(1, presetThreads),
                presetRam,
                preset.Name);

            Console.WriteLine(
                $"Preset '{preset.Name}' ({preset.CpuMatch ?? "generic"}): " +
                $"{recommendation.CoreCount} core(s), CPU {recommendation.CpuPercent:0.##}% of them, " +
                $"RAM {recommendation.RamMegabytes} MB");
            Console.WriteLine();

            if (cores is null && coreCount is null)
            {
                cores = Enumerable.Range(0, recommendation.CoreCount).ToList();
            }

            cpuPercent ??= recommendation.CpuPercent;
            ramMegabytes ??= recommendation.RamMegabytes;
        }

        if (parsed.Auto &&
            cores is null &&
            coreCount is null &&
            cpuPercent is null &&
            ramMegabytes is null &&
            preset is null)
        {
            SoftwareInfo info = SoftwareDetector.Detect(parsed.ExecutablePath!);
            CategoryDefaults defaults = CategoryDefaults.For(info.Category);
            if (defaults.LimitByDefault)
            {
                if (defaults.CoreCount is int autoCores)
                {
                    cores = Enumerable.Range(0, autoCores).ToList();
                }

                cpuPercent = defaults.CpuPercent;
                ramMegabytes = defaults.RamMegabytes;
                Console.WriteLine(
                    $"Auto              : {info.Summary} -> " +
                    $"{defaults.CoreCount?.ToString(CultureInfo.InvariantCulture) ?? "all"} core(s), " +
                    $"CPU {defaults.CpuPercent?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"}%, " +
                    $"RAM {defaults.RamMegabytes?.ToString(CultureInfo.InvariantCulture) ?? "-"} MB");
            }
            else
            {
                Console.WriteLine(
                    $"Auto              : {info.Summary} -> category {info.Category} gets no automatic limits");
            }
        }

        if (cores is not null && coreCount is not null)
        {
            throw new ArgumentException("Both Cores and CoreCount are configured; the preset file is invalid.");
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
            ExecutablePath = parsed.ExecutablePath!,
            Arguments = parsed.TargetArguments,
            CoreIndices = coreIndices,
            CpuPercent = cpuPercent,
            RamMegabytes = ramMegabytes,
            KillOnJobClose = parsed.KillOnClose,
            CreateNewConsole = parsed.NewConsole,
            WorkingDirectory = parsed.WorkingDirectory,
            Priority = parsed.Priority,
        };
    }

    internal static void PrintPlan(LaunchPlan plan)
    {
        Console.WriteLine($"Target            : {plan.Options.ExecutablePath}");
        Console.WriteLine(
            $"Target arguments  : {(plan.Options.Arguments.Count == 0 ? "(none)" : string.Join(' ', plan.Options.Arguments))}");
        Console.WriteLine($"Logical processors: {plan.TotalLogicalProcessors}");

        if (plan.AffinityRestricted)
        {
            Console.WriteLine($"Selected cores    : {plan.SelectedCoreCount} ({OutputFormat.CoreList(plan.Options.CoreIndices)})");
            Console.WriteLine($"Affinity mask     : 0x{plan.Limits.AffinityMask.ToUInt64():X16}");
        }
        else
        {
            Console.WriteLine($"Selected cores    : all ({plan.SelectedCoreCount})");
        }

        if (plan.CpuLimited)
        {
            Console.WriteLine(
                $"CPU hard cap      : {plan.EffectivePercentOfSelectedCores:0.##}% of selected cores = " +
                $"{plan.EffectivePercentOfSystem:0.##}% of system (Windows rate {plan.CpuRateHundredths})");
        }
        else
        {
            Console.WriteLine("CPU hard cap      : none");
        }

        Console.WriteLine(plan.JobMemoryLimitBytes > 0
            ? $"RAM limit         : {plan.JobMemoryLimitBytes / (1024.0 * 1024.0):0.#} MiB"
            : "RAM limit         : none");
        Console.WriteLine($"Kill on close     : {(plan.Limits.KillOnJobClose ? "yes" : "no")}");
        if (plan.Priority is JobPriority priority)
        {
            Console.WriteLine($"Priority          : {JobPriorityMap.ToCliValue(priority)}");
        }

        Console.WriteLine();
    }

    private static void PrintSnapshot(JobSnapshot snapshot)
    {
        Console.WriteLine($"Job CPU time      : {snapshot.TotalCpuTime:hh\\:mm\\:ss\\.fff}");
        Console.WriteLine($"Peak job memory   : {snapshot.PeakJobMemoryUsed / (1024.0 * 1024.0):0.#} MiB");
        Console.WriteLine($"Processes         : {snapshot.TotalProcesses} total, {snapshot.ActiveProcesses} active");
    }
}
