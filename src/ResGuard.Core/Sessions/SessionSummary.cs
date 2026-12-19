namespace ResGuard.Core.Sessions;

public enum StatusTone
{
    Idle,
    Running,
    Error,
}

/// <summary>Pure state derived from the number of governed sessions.</summary>
public sealed record SessionSummary(int RunningCount)
{
    public bool CanStopAll => RunningCount > 0;

    public bool IsIdle => RunningCount == 0;

    public StatusTone Tone => IsIdle ? StatusTone.Idle : StatusTone.Running;

    public static SessionSummary From(int runningCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(runningCount);
        return new SessionSummary(runningCount);
    }
}
