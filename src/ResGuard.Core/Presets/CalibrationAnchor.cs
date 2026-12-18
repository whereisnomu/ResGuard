namespace ResGuard.Core.Presets;

/// <summary>
/// Maps public PassMark single-thread values onto the relative ResGuard score.
/// The anchor is one measured (CPU, ResGuard score, PassMark single-thread) triple.
/// </summary>
public sealed record CalibrationAnchor
{
    public required string Cpu { get; init; }

    public required double ResGuardScore { get; init; }

    public required double PassmarkSingleThread { get; init; }

    public string? MeasuredAt { get; init; }

    public string? Source { get; init; }

    /// <summary>Relative uncertainty applied to every estimated preset score range.</summary>
    public double UncertaintyFraction { get; init; } = 0.15;
}
