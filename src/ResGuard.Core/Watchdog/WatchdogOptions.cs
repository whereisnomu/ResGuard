namespace ResGuard.Core.Watchdog;

/// <summary>Contract between the launcher and its watchdog process.</summary>
public sealed record WatchdogOptions
{
    public required int ParentProcessId { get; init; }

    public int? TargetProcessId { get; init; }

    public string? JobName { get; init; }

    public required string JournalPath { get; init; }

    /// <summary>Auto-reset event set by the launcher every few hundred milliseconds.</summary>
    public string? HeartbeatEventName { get; init; }

    /// <summary>Manual-reset event set for an orderly shutdown.</summary>
    public string? ShutdownEventName { get; init; }

    /// <summary>Maximum silence before the launcher is considered hung.</summary>
    public int HeartbeatTimeoutMilliseconds { get; init; } = 1000;

    /// <summary>Rollback is expected to finish within this budget.</summary>
    public int RollbackDeadlineMilliseconds { get; init; } = 1000;

    public bool TerminateTargetOnRollback { get; init; } = true;
}
