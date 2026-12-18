namespace ResGuard.Core.Watchdog;

public sealed record WatchdogOutcome(
    string Reason,
    bool RolledBack,
    TimeSpan Elapsed,
    IReadOnlyList<string> Actions,
    bool WithinDeadline)
{
    /// <summary>0 = orderly stop, 2 = rollback done, 3 = rollback exceeded its deadline.</summary>
    public int ExitCode => !RolledBack ? 0 : WithinDeadline ? 2 : 3;
}
