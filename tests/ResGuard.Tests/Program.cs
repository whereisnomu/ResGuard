using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using ResGuard.Core.Host;

namespace ResGuard.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            switch (args[0])
            {
                case "stress":
                    return Stress(args);
                case "allocate":
                    return Allocate(args);
                case "report":
                    return Report(args);
                case "hold":
                    return Hold(args);
                case "hardware":
                    return PrintHardware();
                case "io":
                    return WriteIo(args);
            }
        }

        bool integration = args.Contains("--integration");
        var runner = new TestRunner();

        NativeLayoutTests.Run(runner);
        LimitPolicyTests.Run(runner);
        LaunchPlanTests.Run(runner);
        CommandLineTests.Run(runner);
        ProcessLauncherTests.Run(runner);
        PresetTests.Run(runner);
        PresetAdvisorTests.Run(runner);
        WatchdogTests.Run(runner);
        ShortcutTests.Run(runner);
        ProfileTests.Run(runner);
        CoreSelectionTests.Run(runner);
        SessionSummaryTests.Run(runner);
        VramDiskTests.Run(runner);
        UiSettingsTests.Run(runner);
        SoftwareTests.Run(runner);
        HardwareTests.Run(runner);
        GraphicsTests.Run(runner, integration);
        CalibrationTests.Run(runner);

        if (integration)
        {
            AttachTests.Run(runner);
            JobIntegrationTests.Run(runner);
        }
        else
        {
            Console.WriteLine("Skipping process-launching tests. Pass --integration to include them.");
        }

        return runner.ExitCode;
    }

    /// <summary>CPU burner used to demonstrate the CPU hard cap.</summary>
    private static int Stress(string[] args)
    {
        int seconds = ReadIntOption(args, "--seconds", 10);
        var elapsed = Stopwatch.StartNew();
        double accumulator = 1.0;
        while (elapsed.Elapsed.TotalSeconds < seconds)
        {
            for (int i = 0; i < 1_000_000; i++)
            {
                accumulator = Math.Sqrt(accumulator + i) + 1.0000001;
            }
        }

        Console.WriteLine($"stress: {seconds}s, sink={accumulator.ToString("0.###", CultureInfo.InvariantCulture)}");
        return 0;
    }

    /// <summary>Committed-memory fixture used to demonstrate the job memory limit.</summary>
    private static int Allocate(string[] args)
    {
        int megabytes = ReadIntOption(args, "--mb", 1024);
        int seconds = ReadIntOption(args, "--seconds", 3);
        const int blockMegabytes = 4;
        const int blockSize = blockMegabytes * 1024 * 1024;

        var blocks = new List<byte[]>();
        try
        {
            while (blocks.Count * blockMegabytes < megabytes)
            {
                var block = new byte[blockSize];
                for (int offset = 0; offset < block.Length; offset += 4096)
                {
                    block[offset] = 1;
                }

                blocks.Add(block);
            }
        }
        catch (OutOfMemoryException)
        {
            Console.WriteLine($"allocate: job memory limit hit after {blocks.Count * blockMegabytes} MB");
            return 3;
        }

        Console.WriteLine($"allocate: committed {blocks.Count * blockMegabytes} MB");
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        return 0;
    }

    /// <summary>Writes this process's effective affinity so job tests can verify it.</summary>
    private static int Report(string[] args)
    {
        string? file = null;
        for (int index = 1; index < args.Length; index++)
        {
            if (args[index] == "--file" && index + 1 < args.Length)
            {
                file = args[++index];
            }
        }

        if (file is null)
        {
            Console.Error.WriteLine("report: --file is required");
            return 2;
        }

        using var process = Process.GetCurrentProcess();
        ulong affinity = unchecked((ulong)process.ProcessorAffinity.ToInt64());
        string text =
            $"affinity=0x{affinity:X}{Environment.NewLine}" +
            $"processors={Environment.ProcessorCount}{Environment.NewLine}" +
            $"pid={Environment.ProcessId}{Environment.NewLine}" +
            $"architecture={RuntimeInformation.ProcessArchitecture}{Environment.NewLine}";

        File.WriteAllText(file, text);
        Console.Write(text);
        return 0;
    }

    private static int Hold(string[] args)
    {
        int seconds = ReadIntOption(args, "--seconds", 30);
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        return 0;
    }

    /// <summary>Disk writer used to verify I/O rate control.</summary>
    private static int WriteIo(string[] args)
    {
        int megabytes = ReadIntOption(args, "--mb", 20);
        int delaySeconds = ReadIntOption(args, "--delay", 0);
        string? file = null;
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (args[index] == "--file")
            {
                file = args[index + 1];
            }
        }

        if (file is null)
        {
            Console.Error.WriteLine("io: --file is required");
            return 2;
        }

        byte[] block = new byte[1024 * 1024];
        Random.Shared.NextBytes(block);
        if (delaySeconds > 0)
        {
            Thread.Sleep(TimeSpan.FromSeconds(delaySeconds));
        }

        using (var stream = new FileStream(
            file,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            1 << 20,
            FileOptions.WriteThrough))
        {
            for (int index = 0; index < megabytes; index++)
            {
                stream.Write(block, 0, block.Length);
            }

            stream.Flush(flushToDisk: true);
        }

        Console.WriteLine($"io: wrote {megabytes} MB to {file}");
        return 0;
    }

    /// <summary>Prints the detected hardware profile (diagnostic evidence).</summary>
    private static int PrintHardware()
    {
        CpuTopology topology = CpuTopology.Detect();
        CpuIdentity identity = CpuIdentity.Detect();
        MemoryStatus memory = MemoryStatus.Query();
        PowerProfile power = PowerProfile.Detect();

        Console.WriteLine($"CPU: {SystemInfo.GetProcessorName() ?? "?"}");
        Console.WriteLine($"Cores/threads: {topology.PhysicalCores}/{topology.LogicalProcessors} (SMT {topology.SmtEnabled})");
        Console.WriteLine($"Caches: L2 {topology.L2CacheBytes / (1024 * 1024)} MB, L3 {topology.L3CacheBytes / (1024 * 1024)} MB");
        Console.WriteLine($"Packages/groups/NUMA: {topology.Packages}/{topology.ProcessorGroups}/{topology.NumaNodes}");
        Console.WriteLine($"CPUID: {identity.Vendor} family {identity.Family} model {identity.Model} step {identity.Stepping}");
        Console.WriteLine($"Memory: {memory.TotalMegabytes} MB total, {memory.AvailableMegabytes} MB available, load {memory.LoadPercent}%");
        Console.WriteLine($"Power: {power.SchemeName}, battery={power.HasBattery}, ac={power.OnAcPower}");
        Console.WriteLine("Logical CPUs: " + string.Join(
            ", ",
            CpuTopology.EnumerateLogicalCpus().Select(cpu => $"{cpu.LogicalIndex}->core{cpu.PhysicalCore}/eff{cpu.EfficiencyClass}")));
        Console.WriteLine("Default 2 cores: " + string.Join(", ", CpuTopology.DefaultCoreIndices(2)));
        Console.WriteLine("One thread/core: " + string.Join(", ", CpuTopology.OneThreadPerCore()));
        Console.WriteLine("P-cores: " + string.Join(", ", CpuTopology.PerformanceCoreIndices()));

        foreach (GpuAdapter gpu in GpuAdapters.Enumerate())
        {
            Console.WriteLine($"GPU: {gpu.Name} [{gpu.Class}, {gpu.MemoryLabel}, {gpu.HardwareLabel}]");
        }

        return 0;
    }

    private static int ReadIntOption(string[] args, string name, int fallback)
    {
        for (int index = 0; index < args.Length - 1; index++)
        {
            if (args[index] == name &&
                int.TryParse(args[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                return value;
            }
        }

        return fallback;
    }
}
