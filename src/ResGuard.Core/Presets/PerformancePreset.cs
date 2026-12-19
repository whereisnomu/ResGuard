using ResGuard.Core.Jobs;

namespace ResGuard.Core.Presets;

/// <summary>
/// A curated performance tier independent of a specific CPU model
/// (potato, low, medium, high, emulator, retro).
/// </summary>
public sealed record PerformancePreset
{
    public required string Name { get; init; }

    public required string Label { get; init; }

    public string? Description { get; init; }

    public required int CoreCount { get; init; }

    public required double CpuPercent { get; init; }

    public required ulong RamMegabytes { get; init; }

    public ulong? ProcessMemoryMegabytes { get; init; }

    public JobPriority Priority { get; init; } = JobPriority.Normal;

    public uint FpsLimit { get; init; } = 60;

    public bool HookEnabled { get; init; }
}
