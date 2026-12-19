namespace ResGuard.Core.Presets;

/// <summary>
/// One hardware profile in the preset database. Recommended limits are not stored:
/// <see cref="PresetAdvisor"/> derives them from the score and the machine size, so
/// the safety floors are applied in exactly one place.
/// </summary>
public sealed record ResourcePreset
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Approximate release year of the hardware, used for era filters.</summary>
    public int? Year { get; init; }

    /// <summary>Representative GPU of the configuration, used for search.</summary>
    public string? Gpu { get; init; }

    /// <summary>Substring matched against the marketing CPU name, e.g. "Celeron N4020".</summary>
    public string? CpuMatch { get; init; }

    public int? Cores { get; init; }

    public int? Threads { get; init; }

    public ulong? TypicalRamMegabytes { get; init; }

    /// <summary>
    /// Public PassMark single-thread rating. Converted to a ResGuard score through
    /// <see cref="CalibrationAnchor"/>; it is a reference value, not a measurement
    /// made by this tool.
    /// </summary>
    public double? ReferencePassmarkSingleThread { get; init; }

    public string? Source { get; init; }

    public PresetDataQuality DataQuality { get; init; } = PresetDataQuality.Estimated;

    /// <summary>Explicit measured range; overrides the anchor-based estimate.</summary>
    public double? MinCpuScore { get; init; }

    /// <summary>Explicit measured range; overrides the anchor-based estimate.</summary>
    public double? MaxCpuScore { get; init; }
}
