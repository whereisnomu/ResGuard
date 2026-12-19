using System.Globalization;
using ResGuard.Core.Host;
using ResGuard.Core.Presets;

namespace ResGuard.Cli;

internal static class PresetsCommand
{
    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  resguard presets list [--preset-file <path>]");
            Console.WriteLine("  resguard presets show <name> [--preset-file <path>]");
            Console.WriteLine("  resguard presets match <cpu name> [--preset-file <path>]");
            return 0;
        }

        string action = args[0];
        string? presetFile = null;
        string? name = null;
        for (int index = 1; index < args.Length; index++)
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
                default:
                    if (name is not null)
                    {
                        throw new ArgumentException($"Unexpected argument '{args[index]}'.");
                    }

                    name = args[index];
                    break;
            }
        }

        PresetCatalog catalog = PresetStore.Load(presetFile ?? "presets.json");
        return action switch
        {
            "list" => List(catalog),
            "show" => Show(catalog, name),
            "match" => Match(catalog, name),
            _ => throw new ArgumentException($"Unknown presets action '{action}'."),
        };
    }

    private static int List(PresetCatalog catalog)
    {
        Console.WriteLine($"{catalog.Presets.Count} preset(s), schema {catalog.SchemaVersion}");
        if (catalog.Anchor is { } anchor)
        {
            Console.WriteLine(
                $"Anchor: {anchor.Cpu} = {anchor.ResGuardScore.ToString("0.##", CultureInfo.InvariantCulture)} " +
                $"(PassMark ST {anchor.PassmarkSingleThread.ToString("0", CultureInfo.InvariantCulture)})");
        }

        Console.WriteLine();
        foreach (ResourcePreset preset in catalog.Presets)
        {
            string range = catalog.ScoreRange(preset) is { } value
                ? $"{value.Min.ToString("0.#", CultureInfo.InvariantCulture)}..{value.Max.ToString("0.#", CultureInfo.InvariantCulture)}"
                : "no score";
            Console.WriteLine(
                $"  {preset.Name,-32} {preset.CpuMatch ?? "generic",-28} " +
                $"{preset.Cores?.ToString(CultureInfo.InvariantCulture) ?? "?"}C/" +
                $"{preset.Threads?.ToString(CultureInfo.InvariantCulture) ?? "?"}T " +
                $"{range,-14} {preset.DataQuality}");
        }

        return 0;
    }

    private static int Match(PresetCatalog catalog, string? cpuName)
    {
        if (cpuName is null)
        {
            throw new ArgumentException("CPU name is required: resguard presets match <cpu name>.");
        }

        ResourcePreset? preset = catalog.FindByCpu(cpuName);
        if (preset is null)
        {
            Console.WriteLine($"No preset matches CPU '{cpuName}'.");
            return 1;
        }

        Console.WriteLine($"Matched: {preset.Name} ({preset.CpuMatch})");
        if (catalog.ScoreRange(preset) is { } range)
        {
            Console.WriteLine(
                $"Score range: {range.Min.ToString("0.#", CultureInfo.InvariantCulture)}.." +
                $"{range.Max.ToString("0.#", CultureInfo.InvariantCulture)}");
        }

        return 0;
    }

    private static int Show(PresetCatalog catalog, string? name)
    {
        if (name is null)
        {
            throw new ArgumentException("Preset name is required: resguard presets show <name>.");
        }

        ResourcePreset preset = catalog.Find(name)
            ?? throw new ArgumentException($"Preset '{name}' was not found.");

        Console.WriteLine($"Name        : {preset.Name}");
        Console.WriteLine($"Description : {preset.Description ?? "(none)"}");
        Console.WriteLine($"CPU match   : {preset.CpuMatch ?? "(generic)"}");
        Console.WriteLine($"Cores/threads: {preset.Cores?.ToString(CultureInfo.InvariantCulture) ?? "?"}/{preset.Threads?.ToString(CultureInfo.InvariantCulture) ?? "?"}");
        Console.WriteLine($"Typical RAM : {preset.TypicalRamMegabytes?.ToString(CultureInfo.InvariantCulture) ?? "?"} MB");
        Console.WriteLine($"PassMark ST : {preset.ReferencePassmarkSingleThread?.ToString("0", CultureInfo.InvariantCulture) ?? "(none)"}");
        Console.WriteLine($"Est. score  : {catalog.EstimatedScore(preset)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "(none)"}");
        if (catalog.ScoreRange(preset) is { } range)
        {
            Console.WriteLine($"Score range : {range.Min.ToString("0.#", CultureInfo.InvariantCulture)}..{range.Max.ToString("0.#", CultureInfo.InvariantCulture)}");
        }

        Console.WriteLine($"Quality     : {preset.DataQuality}");
        Console.WriteLine($"Source      : {preset.Source ?? "(none)"}");

        if (catalog.EstimatedScore(preset) is double score)
        {
            PresetRecommendation recommendation = PresetAdvisor.Recommend(
                score,
                Math.Max(1, preset.Threads ?? Environment.ProcessorCount),
                preset.TypicalRamMegabytes ?? SystemInfo.GetTotalRamMegabytes());
            Console.WriteLine();
            Console.WriteLine(
                $"Recommended : {recommendation.CoreCount} core(s), " +
                $"CPU {recommendation.CpuPercent.ToString("0.##", CultureInfo.InvariantCulture)}% of them, " +
                $"RAM {recommendation.RamMegabytes} MB");
        }

        return 0;
    }
}
