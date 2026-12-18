using ResGuard.Core.Calibration;

namespace ResGuard.Core.Presets;

/// <summary>Safe limit suggestion derived from a CPU score and the machine size.</summary>
public sealed record PresetRecommendation
{
    public required double Score { get; init; }

    public required CpuTier Tier { get; init; }

    public required int CoreCount { get; init; }

    public required double CpuPercent { get; init; }

    public required ulong RamMegabytes { get; init; }

    public string? MatchedPreset { get; init; }

    public required IReadOnlyList<string> Rationale { get; init; }
}
