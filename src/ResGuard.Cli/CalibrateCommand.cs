using System.Globalization;
using ResGuard.Core.Calibration;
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

        Console.WriteLine("Running CPU micro-benchmark (single thread)...");
        CpuCalibrationResult result = CpuCalibrator.Run();
        Console.WriteLine($"Score             : {result.Score:0.00}");
        Console.WriteLine($"Integer           : {result.IntegerMops:0.0} Mops/s");
        Console.WriteLine($"Floating point    : {result.FloatingPointMops:0.0} Mops/s");
        Console.WriteLine($"Elapsed           : {result.Elapsed.TotalMilliseconds:0} ms on {result.LogicalProcessors} logical processor(s)");
        Console.WriteLine($"Architecture      : {result.Architecture}");

        string path = presetFile ?? "presets.json";
        if (!File.Exists(path))
        {
            Console.WriteLine($"Preset file '{path}' not found; skipping preset matching.");
            return 0;
        }

        PresetCatalog catalog = PresetStore.Load(path);
        IReadOnlyList<ResourcePreset> matches = catalog.MatchScore(result.Score);
        if (matches.Count == 0)
        {
            Console.WriteLine($"No preset in '{path}' matches score {result.Score:0.00}.");
            return 0;
        }

        Console.WriteLine($"Matching presets in '{path}':");
        foreach (ResourcePreset preset in matches)
        {
            Console.WriteLine(
                $"  - {preset.Name}: cores={DescribeCores(preset)}, " +
                $"cpu={preset.CpuPercent?.ToString(CultureInfo.InvariantCulture) ?? "none"}, " +
                $"ram={preset.RamMegabytes?.ToString(CultureInfo.InvariantCulture) ?? "none"} MB");
        }

        return 0;
    }

    private static string DescribeCores(ResourcePreset preset)
    {
        if (preset.Cores is { Count: > 0 } cores)
        {
            return OutputFormat.CoreList(cores);
        }

        return preset.CoreCount?.ToString(CultureInfo.InvariantCulture) ?? "all";
    }
}
