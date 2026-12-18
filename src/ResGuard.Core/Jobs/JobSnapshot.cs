namespace ResGuard.Core.Jobs;

/// <summary>Point-in-time accounting for a Job Object.</summary>
public sealed record JobSnapshot(
    TimeSpan TotalUserTime,
    TimeSpan TotalKernelTime,
    uint TotalProcesses,
    uint ActiveProcesses,
    uint TotalTerminatedProcesses,
    ulong PeakJobMemoryUsed,
    ulong PeakProcessMemoryUsed)
{
    public TimeSpan TotalCpuTime => TotalUserTime + TotalKernelTime;
}
