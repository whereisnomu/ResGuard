using System.Globalization;
using ResGuard.Core.Calibration;
using ResGuard.Core.Host;
using ResGuard.Core.Presets;

namespace ResGuard.Cli;

internal static class CalibrateCommand
{
    public static int Run(string[] args)
    {
        string? presetFile = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--preset-file":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("Option '--preset-file' requires a value.");
                    }

                    presetFile = args[++index];
                    break;
                case "-h" or "--help":
                    Console.WriteLine("Usage: resguard calibrate [--preset-file <path>]");
                    return 0;
                default:
                    throw new ArgumentException($"Unknown calibrate option '{args[index]}'.");
            }
        }

        Console.WriteLine("Running CPU micro-benchmark (single thread + parallel scaling)...");
        CpuCalibrationResult result = CpuCalibrator.Run();
        Console.WriteLine($"Score             : {result.Score:0.00} (relative to this build)");
        Console.WriteLine($"Integer           : {result.IntegerMops:0.0} Mops/s");
        Console.WriteLine($"Floating point    : {result.FloatingPointMops:0.0} Mops/s");
        Console.WriteLine($"Parallel integer  : {result.MultiThreadIntegerMops:0.0} Mops/s");
        Console.WriteLine($"Scaling           : {result.ScalingEfficiency * 100:0.0}% across {result.LogicalProcessors} logical CPU(s)");
        Console.WriteLine($"Elapsed           : {result.Elapsed.TotalMilliseconds:0} ms");
        Console.WriteLine($"Architecture      : {result.Architecture}");

        GpuBenchmarkResult? gpu = GpuBenchmark.TryMeasure();
        Console.WriteLine(gpu is null
            ? "GPU copy bandwidth: unavailable (ResGuard.Bench.dll or D3D11 device missing)"
            : $"GPU copy bandwidth: {gpu.CopyBandwidthGigabytesPerSecond.ToString("0.0", CultureInfo.InvariantCulture)} GB/s " +
              $"(PCI {gpu.VendorId.ToString("X4", CultureInfo.InvariantCulture)}:{gpu.DeviceId.ToString("X4", CultureInfo.InvariantCulture)}, " +
              $"VRAM {gpu.DedicatedVideoMemoryGigabytes.ToString("0.##", CultureInfo.InvariantCulture)} GB, " +
              $"{gpu.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms)");

        string? cpuName = SystemInfo.GetProcessorName();
        ulong ramMegabytes = SystemInfo.GetTotalRamMegabytes();
        Console.WriteLine($"CPU               : {cpuName ?? "(unknown)"}");
        Console.WriteLine($"Memory            : {ramMegabytes} MB available");
        Console.WriteLine();

        PresetRecommendation recommendation = PresetAdvisor.Recommend(
            result.Score,
            result.LogicalProcessors,
            ramMegabytes);
        Console.WriteLine($"Tier              : {recommendation.Tier}");
        Console.WriteLine(
            $"Recommended       : {recommendation.CoreCount} core(s), " +
            $"CPU {recommendation.CpuPercent.ToString("0.##", CultureInfo.InvariantCulture)}% of them, " +
            $"RAM {recommendation.RamMegabytes} MB");
        foreach (string reason in recommendation.Rationale)
        {
            Console.WriteLine($"  - {reason}");
        }

        string path = presetFile ?? "presets.json";
        if (!File.Exists(path))
        {
            Console.WriteLine();
            Console.WriteLine($"Preset file '{path}' not found; skipping preset matching.");
            return 0;
        }

        PresetCatalog catalog = PresetStore.Load(path);
        Console.WriteLine();
        ResourcePreset? byName = catalog.FindByCpu(cpuName);
        if (byName is not null)
        {
            Console.WriteLine($"CPU matches preset: {byName.Name} ({byName.CpuMatch})");
        }

        IReadOnlyList<ResourcePreset> matches = catalog.MatchScore(result.Score);
        if (matches.Count == 0)
        {
            double[] maxima = catalog.Presets
                .Select(catalog.ScoreRange)
                .Where(range => range is not null)
                .Select(range => range!.Value.Max)
                .ToArray();
            double? highest = maxima.Length == 0 ? null : maxima.Max();

            if (highest is double max && result.Score > max)
            {
                Console.WriteLine(
                    $"Score is above every shipped weak-hardware preset (max {max:0.#}); the recommendation above is generic.");
            }
            else
            {
                Console.WriteLine($"No preset in '{path}' matches score {result.Score:0.00}.");
            }

            return 0;
        }

        Console.WriteLine($"Matching presets in '{path}' (estimated ranges):");
        foreach (ResourcePreset preset in matches.Take(5))
        {
            (double min, double max) = catalog.ScoreRange(preset)!.Value;
            Console.WriteLine(
                $"  - {preset.Name}: {preset.CpuMatch ?? "generic"}, " +
                $"range {min.ToString("0.#", CultureInfo.InvariantCulture)}..{max.ToString("0.#", CultureInfo.InvariantCulture)}, " +
                $"quality {preset.DataQuality}");

            if (catalog.EstimatedScore(preset) is double targetScore)
            {
                double cap = ThrottleCalculator.ComputePercent(
                    result.Score, targetScore, Environment.ProcessorCount);
                Console.WriteLine(
                    $"      emulate: CPU cap {cap.ToString("0.##", CultureInfo.InvariantCulture)}% " +
                    $"(target score {targetScore.ToString("0.#", CultureInfo.InvariantCulture)})");
            }
        }

        return 0;
    }
}
