using System.Text.Json;
using ResGuard.Core.Validation;

namespace ResGuard.Core.Presets;

/// <summary>Loads, validates and saves the JSON preset database.</summary>
public static class PresetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static PresetCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using FileStream stream = File.OpenRead(path);
        PresetCatalog catalog = JsonSerializer.Deserialize<PresetCatalog>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Preset file '{path}' contains no catalog.");

        Validate(catalog, Environment.ProcessorCount);
        return catalog;
    }

    public static void Save(string path, PresetCatalog catalog, int logicalProcessors)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate(catalog, logicalProcessors);

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using FileStream stream = File.Create(path);
        JsonSerializer.Serialize(stream, catalog, JsonOptions);
    }

    public static void Validate(PresetCatalog catalog, int logicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentOutOfRangeException.ThrowIfLessThan(logicalProcessors, 1);

        if (catalog.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Unsupported preset schema version {catalog.SchemaVersion}; expected 1.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ResourcePreset preset in catalog.Presets)
        {
            Validate(preset, logicalProcessors);
            if (!names.Add(preset.Name))
            {
                throw new InvalidDataException($"Duplicate preset name '{preset.Name}'.");
            }
        }
    }

    public static void Validate(ResourcePreset preset, int logicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            throw new InvalidDataException("Preset name must not be empty.");
        }

        if (preset.CoreCount is int coreCount)
        {
            if (coreCount < 1 || coreCount > logicalProcessors)
            {
                throw new InvalidDataException(
                    $"Preset '{preset.Name}': core count must be in 1..{logicalProcessors}.");
            }
        }

        if (preset.Cores is { Count: > 0 } cores)
        {
            if (preset.CoreCount is not null)
            {
                throw new InvalidDataException(
                    $"Preset '{preset.Name}': CoreCount and Cores are mutually exclusive.");
            }

            if (logicalProcessors <= 64)
            {
                LimitPolicy.BuildAffinityMask(cores, logicalProcessors);
            }
            else if (cores.Any(core => core < 0 || core >= logicalProcessors))
            {
                throw new InvalidDataException(
                    $"Preset '{preset.Name}': core index is outside 0..{logicalProcessors - 1}.");
            }
        }

        int selectedCores = preset.Cores is { Count: > 0 } explicitCores
            ? explicitCores.Distinct().Count()
            : preset.CoreCount ?? logicalProcessors;

        if (preset.CpuPercent is double cpuPercent)
        {
            if (double.IsNaN(cpuPercent) || cpuPercent <= 0 || cpuPercent > 100)
            {
                throw new InvalidDataException(
                    $"Preset '{preset.Name}': CPU percent must be in (0, 100].");
            }

            if (cpuPercent / 100.0 * selectedCores < LimitPolicy.MinimumCpuShareOfOneCore)
            {
                double minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(selectedCores);
                throw new InvalidDataException(
                    $"Preset '{preset.Name}': CPU limit is below 5% of one logical core; minimum is {minimum:0.###}%.");
            }
        }

        if (preset.RamMegabytes is ulong ramMegabytes && ramMegabytes < LimitPolicy.MinimumRamMegabytes)
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': RAM limit must be at least {LimitPolicy.MinimumRamMegabytes} MB.");
        }

        if (preset.MinCpuScore is double min && preset.MaxCpuScore is double max && min > max)
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': MinCpuScore must not exceed MaxCpuScore.");
        }
    }
}
