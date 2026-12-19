namespace ResGuard.Core.Jobs;

/// <summary>Builds the volume-scoped disk I/O limit for a target executable.</summary>
public static class DiskLimit
{
    public static JobIoLimits? Create(string executablePath, ulong megabytesPerSecond, ulong iops)
    {
        if (megabytesPerSecond == 0 && iops == 0)
        {
            return null;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string volume = Path.GetPathRoot(Path.GetFullPath(executablePath))
            ?? throw new ArgumentException("Cannot determine the target volume.", nameof(executablePath));

        return new JobIoLimits
        {
            MaxBandwidthBytesPerSecond = megabytesPerSecond > 0
                ? checked((long)(megabytesPerSecond * 1024 * 1024))
                : 0,
            MaxIops = iops > 0 ? checked((long)iops) : 0,
            VolumeName = volume,
        };
    }
}
