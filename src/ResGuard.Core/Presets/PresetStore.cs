using System.Text.Json;
using System.Text.Json.Serialization;
using ResGuard.Core.Validation;

namespace ResGuard.Core.Presets;

/// <summary>Loads, validates and saves the JSON preset database.</summary>
public static class PresetStore
{
    public const int CurrentSchemaVersion = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static PresetCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        using FileStream stream = File.OpenRead(path);
        PresetCatalog catalog = JsonSerializer.Deserialize<PresetCatalog>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Preset file '{path}' contains no catalog.");

        Validate(catalog);
        return catalog;
    }

    public static void Save(string path, PresetCatalog catalog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate(catalog);

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using FileStream stream = File.Create(path);
        JsonSerializer.Serialize(stream, catalog, JsonOptions);
    }

    public static void Validate(PresetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (catalog.SchemaVersion is not (2 or 3))
        {
            throw new InvalidDataException(
                $"Unsupported preset schema version {catalog.SchemaVersion}; expected 2 or {CurrentSchemaVersion}.");
        }

        if (catalog.Anchor is not null)
        {
            ValidateAnchor(catalog.Anchor);
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ResourcePreset preset in catalog.Presets)
        {
            Validate(preset, catalog.Anchor);
            if (!names.Add(preset.Name))
            {
                throw new InvalidDataException($"Duplicate preset name '{preset.Name}'.");
            }
        }

        var performanceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PerformancePreset preset in catalog.PerformancePresets)
        {
            ValidatePerformance(preset);
            if (!performanceNames.Add(preset.Name))
            {
                throw new InvalidDataException($"Duplicate performance preset name '{preset.Name}'.");
            }
        }
    }

    public static void ValidatePerformance(PerformancePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            throw new InvalidDataException("Performance preset name must not be empty.");
        }

        if (preset.CoreCount < 1)
        {
            throw new InvalidDataException($"Performance preset '{preset.Name}': cores must be positive.");
        }

        if (double.IsNaN(preset.CpuPercent) || preset.CpuPercent <= 0 || preset.CpuPercent > 100)
        {
            throw new InvalidDataException($"Performance preset '{preset.Name}': CPU percent must be in (0, 100].");
        }

        if (preset.CpuPercent / 100.0 * preset.CoreCount < LimitPolicy.MinimumCpuShareOfOneCore)
        {
            throw new InvalidDataException(
                $"Performance preset '{preset.Name}': CPU is below 5% of one logical core.");
        }

        if (preset.RamMegabytes < LimitPolicy.MinimumRamMegabytes)
        {
            throw new InvalidDataException(
                $"Performance preset '{preset.Name}': RAM must be at least {LimitPolicy.MinimumRamMegabytes} MB.");
        }

        if (preset.ProcessMemoryMegabytes is ulong processMemory &&
            processMemory < LimitPolicy.MinimumRamMegabytes)
        {
            throw new InvalidDataException(
                $"Performance preset '{preset.Name}': per-process memory must be at least {LimitPolicy.MinimumRamMegabytes} MB.");
        }

        if (preset.FpsLimit > 1000)
        {
            throw new InvalidDataException($"Performance preset '{preset.Name}': FPS limit must be 0..1000.");
        }
    }

    /// <summary>Merges an imported catalog into an existing one; imported entries win by name.</summary>
    public static PresetCatalog Merge(PresetCatalog existing, PresetCatalog imported)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(imported);
        Validate(existing);
        Validate(imported);

        var hardware = existing.Presets.ToDictionary(
            preset => preset.Name, StringComparer.OrdinalIgnoreCase);
        foreach (ResourcePreset preset in imported.Presets)
        {
            hardware[preset.Name] = preset;
        }

        var performance = existing.PerformancePresets.ToDictionary(
            preset => preset.Name, StringComparer.OrdinalIgnoreCase);
        foreach (PerformancePreset preset in imported.PerformancePresets)
        {
            performance[preset.Name] = preset;
        }

        return existing with
        {
            SchemaVersion = CurrentSchemaVersion,
            Anchor = existing.Anchor ?? imported.Anchor,
            Presets = hardware.Values.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            PerformancePresets = performance.Values.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    public static void ValidateAnchor(CalibrationAnchor anchor)    {
        ArgumentNullException.ThrowIfNull(anchor);

        if (string.IsNullOrWhiteSpace(anchor.Cpu))
        {
            throw new InvalidDataException("Anchor CPU name must not be empty.");
        }

        if (!(anchor.ResGuardScore > 0))
        {
            throw new InvalidDataException("Anchor ResGuard score must be positive.");
        }

        if (!(anchor.PassmarkSingleThread > 0))
        {
            throw new InvalidDataException("Anchor PassMark single-thread value must be positive.");
        }

        if (anchor.UncertaintyFraction is < 0 or > 0.5)
        {
            throw new InvalidDataException("Anchor uncertainty must be in [0, 0.5].");
        }
    }

    public static void Validate(ResourcePreset preset, CalibrationAnchor? anchor)
    {
        ArgumentNullException.ThrowIfNull(preset);

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            throw new InvalidDataException("Preset name must not be empty.");
        }

        if (preset.Cores is int cores)
        {
            if (cores < 1)
            {
                throw new InvalidDataException($"Preset '{preset.Name}': cores must be positive.");
            }

            if (preset.Threads is int threads && cores > threads)
            {
                throw new InvalidDataException($"Preset '{preset.Name}': cores cannot exceed threads.");
            }
        }

        if (preset.Threads is int threadCount && threadCount < 1)
        {
            throw new InvalidDataException($"Preset '{preset.Name}': threads must be positive.");
        }

        if (preset.TypicalRamMegabytes is ulong ram && ram < LimitPolicy.MinimumRamMegabytes)
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': typical RAM must be at least {LimitPolicy.MinimumRamMegabytes} MB.");
        }

        if (preset.Year is int year && (year < 1990 || year > 2100))
        {
            throw new InvalidDataException($"Preset '{preset.Name}': year must be in 1990..2100.");
        }

        if (preset.ReferencePassmarkSingleThread is double reference && !(reference > 0))
        {
            throw new InvalidDataException($"Preset '{preset.Name}': reference PassMark value must be positive.");
        }

        bool hasMin = preset.MinCpuScore is not null;
        bool hasMax = preset.MaxCpuScore is not null;
        if (hasMin != hasMax)
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': MinCpuScore and MaxCpuScore must be set together.");
        }

        if (hasMin && hasMax && preset.MinCpuScore > preset.MaxCpuScore)
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': MinCpuScore must not exceed MaxCpuScore.");
        }

        if (!hasMin && (preset.ReferencePassmarkSingleThread is null || anchor is null))
        {
            throw new InvalidDataException(
                $"Preset '{preset.Name}': needs an explicit score range or a reference PassMark value plus a catalog anchor.");
        }
    }
}
