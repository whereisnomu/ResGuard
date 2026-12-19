namespace ResGuard.Core.Jobs;

/// <summary>Limits applied to a Job Object. Zero/empty values mean "not limited".</summary>
public sealed record JobLimits
{
    /// <summary>Processor affinity mask for the whole job. <see cref="UIntPtr.Zero"/> leaves affinity untouched.</summary>
    public UIntPtr AffinityMask { get; init; }

    /// <summary>CPU hard cap in hundredths of a percent of total system CPU (1..10000). Zero disables the cap.</summary>
    public uint CpuRateHundredths { get; init; }

    /// <summary>Committed-memory limit for the whole job in bytes. Zero disables the limit.</summary>
    public long JobMemoryLimitBytes { get; init; }

    /// <summary>Committed-memory limit for each process in bytes. Zero disables the limit.</summary>
    public long ProcessMemoryLimitBytes { get; init; }

    /// <summary>When true, closing the last job handle terminates every process in the job.</summary>
    public bool KillOnJobClose { get; init; }

    /// <summary>When true, an unhandled exception in a job process terminates the whole job.</summary>
    public bool DieOnUnhandledException { get; init; }

    /// <summary>Win32 priority class for the whole job. Zero leaves priority untouched.</summary>
    public uint PriorityClass { get; init; }

    /// <summary>Optional disk I/O rate control.</summary>
    public JobIoLimits? IoRateControl { get; init; }
}
