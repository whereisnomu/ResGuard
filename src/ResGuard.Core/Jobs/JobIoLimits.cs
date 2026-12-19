namespace ResGuard.Core.Jobs;

/// <summary>
/// Disk I/O rate control for a job, applied through
/// SetIoRateControlInformationJobObject. Windows rejects a null volume name,
/// so <see cref="VolumeName"/> must be a volume root such as "C:\".
/// </summary>
public sealed record JobIoLimits
{
    public bool Enabled { get; init; } = true;

    /// <summary>Maximum IOPS. Zero means no IOPS cap.</summary>
    public long MaxIops { get; init; }

    /// <summary>Maximum bandwidth in bytes per second. Zero means no bandwidth cap.</summary>
    public long MaxBandwidthBytesPerSecond { get; init; }

    public long ReservationIops { get; init; }

    public string? VolumeName { get; init; }

    public uint BaseIoSize { get; init; } = 4096;
}
