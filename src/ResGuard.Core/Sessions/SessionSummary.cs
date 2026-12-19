namespace ResGuard.Core.Sessions;

/// <summary>Pure state derived from the number of governed sessions.</summary>
public sealed record SessionSummary(int RunningCount)
{
    public bool CanStopAll => RunningCount > 0;

    public bool IsIdle => RunningCount == 0;

    public static SessionSummary From(int runningCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(runningCount);
        return new SessionSummary(runningCount);
    }
}
