namespace ResGuard.Core.Launch;

using ResGuard.Core.Jobs;

/// <summary>User-facing launch configuration. Empty core list means "all logical processors".</summary>
public sealed record LaunchOptions
{
    public required string ExecutablePath { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    public IReadOnlyList<int> CoreIndices { get; init; } = Array.Empty<int>();

    /// <summary>CPU hard cap as a percentage of the selected cores (0..100]. Null disables the cap.</summary>
    public double? CpuPercent { get; init; }

    /// <summary>Job committed-memory limit in MiB (minimum 512). Null disables the limit.</summary>
    public ulong? RamMegabytes { get; init; }

    /// <summary>Per-process committed-memory limit in MiB (minimum 512). Null disables the limit.</summary>
    public ulong? ProcessMemoryMegabytes { get; init; }

    public bool KillOnJobClose { get; init; }

    public bool CreateNewConsole { get; init; }

    public string? WorkingDirectory { get; init; }

    /// <summary>Optional name for the Job Object so a watchdog process can open it.</summary>
    public string? JobName { get; init; }

    /// <summary>Optional Job Object priority class.</summary>
    public JobPriority? Priority { get; init; }

    /// <summary>Optional disk I/O rate control.</summary>
    public JobIoLimits? IoRateControl { get; init; }
}
