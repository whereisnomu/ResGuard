using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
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

        bool human = !parsed.Json && !parsed.Quiet;
        if (human)
        {
            Console.WriteLine($"Detected          : {software.Summary}");
            PrintPlan(plan);
        }

        if (parsed.DryRun)
        {
            if (parsed.Json)
            {
                PrintPlanJson(plan, software);
            }
            else if (human)
            {
                Console.WriteLine("Dry run: target was not started.");
            }

            return 0;
        }

        if (parsed.Json)
        {
            PrintPlanJson(plan, software);
        }

        using LaunchResult result = ProcessLauncher.Start(plan);
        if (human)
        {
            Console.WriteLine($"Started target as PID {result.ProcessId}.");
        }

        int exitCode = WaitForExit(
            result,
            plan.Limits.KillOnJobClose,
            parsed.TimeoutSeconds,
            parsed.StatsIntervalSeconds,
            quiet: !human);

        if (parsed.Json)
        {
            PrintResultJson(result, exitCode);
        }

        return exitCode;
    }

    internal static int WaitForExit(
        LaunchResult result,
        bool killOnJobClose,
        int? timeoutSeconds = null,
        int? statsIntervalSeconds = null,
        bool quiet = false)
    {
        if (!quiet)
        {
            Console.WriteLine(killOnJobClose
                ? "Press Ctrl+C to terminate the governed process tree."
                : "Press Ctrl+C to release the limits and leave the target running.");
            Console.WriteLine();
        }

        using var cancellation = new ConsoleCancellation(result, killOnJobClose);
        var elapsed = Stopwatch.StartNew();
        TimeSpan? timeout = timeoutSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : null;
        TimeSpan? interval = statsIntervalSeconds is int stats ? TimeSpan.FromSeconds(stats) : null;
        TimeSpan lastStats = TimeSpan.Zero;
        bool timedOut = false;

        while (!result.HasExited)
        {
            if (timeout is { } limit && elapsed.Elapsed >= limit)
            {
                timedOut = true;
                if (!quiet)
                {
                    Console.WriteLine($"Timeout {limit.TotalSeconds:0} s reached; terminating the governed tree.");
                }

                try
                {
                    result.Terminate(124);
                }
                catch (Win32Exception)
                {
                    // The tree may have exited at the same moment.
                }

                break;
            }

            if (interval is { } period && elapsed.Elapsed - lastStats >= period)
            {
                lastStats = elapsed.Elapsed;
                if (!quiet)
                {
                    PrintLiveStats(result.Snapshot(), elapsed.Elapsed);
                }
            }

            result.WaitForExit(TimeSpan.FromMilliseconds(250));
        }

        result.WaitForExit(TimeSpan.FromSeconds(5));
        int exitCode = timedOut ? 124 : result.ExitCode;
        if (!quiet)
        {
            PrintSnapshot(result.Snapshot());
            Console.WriteLine(timedOut
                ? "Target was stopped by the timeout."
                : $"Target exited with code {exitCode}.");
        }

        return exitCode;
    }

    private static LaunchOptions BuildOptions(LaunchArguments parsed)
    {
        ResourcePreset? preset = null;
        PresetCatalog? catalog = null;
        if (parsed.PresetName is not null || parsed.PerformancePresetName is not null)
        {
            string path = parsed.PresetFile ?? "presets.json";
            catalog = PresetStore.Load(path);
            if (parsed.PresetName is not null)
            {
                preset = catalog.Find(parsed.PresetName)
                    ?? throw new ArgumentException($"Preset '{parsed.PresetName}' was not found in '{path}'.");
            }
        }

        List<int>? cores = parsed.Cores;
        int? coreCount = parsed.CoreCount;
        double? cpuPercent = parsed.CpuPercent;
        ulong? ramMegabytes = parsed.RamMegabytes;
        ulong? processMemoryMegabytes = parsed.ProcessMemoryMegabytes;
        JobPriority? priority = parsed.Priority;
        JobIoLimits? ioRateControl = null;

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

        if (parsed.PerformancePresetName is not null)
        {
            PerformancePreset performance = catalog!.FindPerformance(parsed.PerformancePresetName)
                ?? throw new ArgumentException(
                    $"Performance preset '{parsed.PerformancePresetName}' was not found.");

            if (cores is null && coreCount is null)
            {
                int targetCores = Math.Min(performance.CoreCount, Environment.ProcessorCount);
                cores = Enumerable.Range(0, Math.Max(1, targetCores)).ToList();
            }

            cpuPercent ??= performance.CpuPercent;
            ramMegabytes ??= performance.RamMegabytes;
            processMemoryMegabytes ??= performance.ProcessMemoryMegabytes;
            priority ??= performance.Priority;
            Console.WriteLine(
                $"Perf preset       : {performance.Label} -> " +
                $"{performance.CoreCount} core(s), CPU {performance.CpuPercent:0.##}%, RAM {performance.RamMegabytes} MB");
        }

        if (parsed.Auto &&
            cores is null &&
            coreCount is null &&
            cpuPercent is null &&
            ramMegabytes is null &&
            processMemoryMegabytes is null &&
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

        ulong diskMbps = parsed.DiskMegabytesPerSecond ?? 0;
        ulong diskIops = parsed.DiskIops ?? 0;
        if (diskMbps > 0 || diskIops > 0)
        {
            string volume = Path.GetPathRoot(parsed.ExecutablePath!)
                ?? throw new ArgumentException("Cannot determine the target volume.");
            ioRateControl = new JobIoLimits
            {
                MaxBandwidthBytesPerSecond = diskMbps > 0 ? checked((long)(diskMbps * 1024 * 1024)) : 0,
                MaxIops = diskIops > 0 ? checked((long)diskIops) : 0,
                VolumeName = volume,
            };
        }

        if (parsed.Monitor)
        {
            cores = null;
            coreCount = null;
            cpuPercent = null;
            ramMegabytes = null;
            processMemoryMegabytes = null;
            ioRateControl = null;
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
            ProcessMemoryMegabytes = processMemoryMegabytes,
            KillOnJobClose = parsed.KillOnClose,
            CreateNewConsole = parsed.NewConsole,
            WorkingDirectory = parsed.WorkingDirectory,
            Priority = priority,
            IoRateControl = ioRateControl,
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
        Console.WriteLine(plan.ProcessMemoryLimitBytes > 0
            ? $"Process RAM limit : {plan.ProcessMemoryLimitBytes / (1024.0 * 1024.0):0.#} MiB"
            : "Process RAM limit : none");
        if (plan.IoRateControl is { } io)
        {
            string bandwidth = io.MaxBandwidthBytesPerSecond > 0
                ? (io.MaxBandwidthBytesPerSecond / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB/s"
                : "no bandwidth cap";
            string iops = io.MaxIops > 0
                ? io.MaxIops.ToString(CultureInfo.InvariantCulture) + " IOPS"
                : "no IOPS cap";
            Console.WriteLine($"Disk limit        : {bandwidth}, {iops} on {io.VolumeName}");
        }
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

    private static void PrintLiveStats(JobSnapshot snapshot, TimeSpan elapsed)
    {
        Console.WriteLine(
            $"[{elapsed:hh\\:mm\\:ss}] CPU {snapshot.TotalCpuTime.TotalSeconds:0.0}s | " +
            $"peak RAM {snapshot.PeakJobMemoryUsed / (1024.0 * 1024.0):0} MB | " +
            $"processes {snapshot.ActiveProcesses}/{snapshot.TotalProcesses}");
    }

    private static void PrintPlanJson(LaunchPlan plan, SoftwareInfo software)
    {
        var payload = new
        {
            type = "plan",
            target = plan.Options.ExecutablePath,
            software = new
            {
                name = software.DisplayName,
                publisher = software.CompanyName,
                version = software.FileVersion,
                category = software.Category.ToString(),
            },
            cores = plan.Options.CoreIndices,
            affinityMask = plan.AffinityRestricted
                ? "0x" + plan.Limits.AffinityMask.ToUInt64().ToString("X", CultureInfo.InvariantCulture)
                : null,
            cpuPercent = plan.Options.CpuPercent,
            cpuRateHundredths = plan.CpuRateHundredths,
            ramMegabytes = plan.JobMemoryLimitBytes > 0 ? plan.JobMemoryLimitBytes / (1024 * 1024) : (long?)null,
            processMemoryMegabytes = plan.ProcessMemoryLimitBytes > 0
                ? plan.ProcessMemoryLimitBytes / (1024 * 1024)
                : (long?)null,
            priority = plan.Priority?.ToString(),
            killOnClose = plan.Limits.KillOnJobClose,
        };

        Console.WriteLine(JsonSerializer.Serialize(payload));
    }

    private static void PrintResultJson(LaunchResult result, int exitCode)
    {
        JobSnapshot snapshot = result.Snapshot();
        var payload = new
        {
            type = "result",
            exitCode,
            cpuSeconds = Math.Round(snapshot.TotalCpuTime.TotalSeconds, 3),
            peakJobMemoryMegabytes = Math.Round(snapshot.PeakJobMemoryUsed / (1024.0 * 1024.0), 1),
            totalProcesses = snapshot.TotalProcesses,
            timedOut = exitCode == 124,
        };

        Console.WriteLine(JsonSerializer.Serialize(payload));
    }
}
