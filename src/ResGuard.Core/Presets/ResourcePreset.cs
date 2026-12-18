namespace ResGuard.Core.Presets;

/// <summary>
/// One named configuration in the preset database. Score ranges are produced by
/// <see cref="Calibration.CpuCalibrator"/>; core, CPU and RAM values are validated
/// against the same safety floors as the CLI.
/// </summary>
public sealed record ResourcePreset
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    public double? MinCpuScore { get; init; }

    public double? MaxCpuScore { get; init; }

    /// <summary>First N logical processors. Mutually exclusive with <see cref="Cores"/>.</summary>
    public int? CoreCount { get; init; }

    /// <summary>Explicit logical processor indices. Mutually exclusive with <see cref="CoreCount"/>.</summary>
    public List<int>? Cores { get; init; }

    /// <summary>CPU hard cap as a percentage of the selected cores.</summary>
    public double? CpuPercent { get; init; }

    public ulong? RamMegabytes { get; init; }
}
