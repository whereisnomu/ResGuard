using ResGuard.Core.Graphics;
using ResGuard.Core.Jobs;
using ResGuard.Core.Software;

namespace ResGuard.Core.Profiles;

/// <summary>Saved per-application settings keyed by the absolute executable path.</summary>
public sealed record AppProfile
{
    public required string ExecutablePath { get; init; }

    public int? CoreCount { get; init; }

    /// <summary>Exact logical CPUs; takes precedence over <see cref="CoreCount"/>.</summary>
    public List<int>? Cores { get; init; }

    public double? CpuPercent { get; init; }

    public ulong? RamMegabytes { get; init; }

    public ulong? DiskMegabytesPerSecond { get; init; }

    public ulong? DiskIops { get; init; }

    public bool KillOnJobClose { get; init; }

    /// <summary>Launch without CPU/RAM/affinity limits, keeping hook and overlay available.</summary>
    public bool MonitorOnly { get; init; }

    public JobPriority Priority { get; init; } = JobPriority.Normal;

    public SoftwareCategory Category { get; init; } = SoftwareCategory.Unknown;

    public bool HookEnabled { get; init; }

    public uint FpsLimit { get; init; } = 60;

    public GpuPreference GpuPreference { get; init; } = GpuPreference.SystemDefault;

    public bool OverlayEnabled { get; init; }

    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}
