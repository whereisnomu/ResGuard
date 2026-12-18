using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ResGuard.Core.Jobs;

namespace ResGuard.Core.Watchdog;

/// <summary>
/// Supervises one launcher process. It rolls back the journal and frees the governed
/// job when the launcher exits, the target fails, or the launcher stops sending
/// heartbeats (hung). It runs in its own process so a launcher crash cannot stop it.
/// </summary>
public static class WatchdogRunner
{
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 258;
    private const uint WaitFailed = 0xFFFF_FFFF;
    private const uint Infinite = 0xFFFF_FFFF;

    public static WatchdogOutcome Run(WatchdogOptions options, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        log ??= _ => { };
        log($"watchdog: parent={options.ParentProcessId}, target={options.TargetProcessId?.ToString(CultureInfo.InvariantCulture) ?? "none"}, job={options.JobName ?? "none"}");

        using SafeProcessHandle? parent = TryOpenProcess(options.ParentProcessId, required: false, log);
        using SafeProcessHandle? target = options.TargetProcessId is int targetPid
            ? TryOpenProcess(targetPid, required: false, log)
            : null;
        using JobObject? job = TryOpenJob(options.JobName, log);
        using EventWaitHandle? heartbeat = OpenEvent(options.HeartbeatEventName, required: true, log);
        using EventWaitHandle? shutdown = OpenEvent(options.ShutdownEventName, required: false, log);

        if (parent is null)
        {
            return Rollback("launcher-unavailable", options, job, target, log);
        }

        var waitHandles = new List<IntPtr>();
        int shutdownIndex = AddHandle(waitHandles, shutdown);
        int parentIndex = AddHandle(waitHandles, parent);
        int targetIndex = AddHandle(waitHandles, target);
        int heartbeatIndex = AddHandle(waitHandles, heartbeat);
        IntPtr[] handles = waitHandles.ToArray();
        uint timeout = heartbeat is not null ? (uint)Math.Max(1, options.HeartbeatTimeoutMilliseconds) : Infinite;

        while (true)
        {
            uint result = NativeMethods.WaitForMultipleObjects((uint)handles.Length, handles, bWaitAll: false, timeout);

            if (result == WaitTimeout)
            {
                log("watchdog: heartbeat timeout");
                return Rollback("heartbeat-timeout", options, job, target, log);
            }

            if (result == WaitFailed)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WaitForMultipleObjects failed.");
            }

            int index = (int)(result - WaitObject0);
            if (index == shutdownIndex)
            {
                log("watchdog: shutdown signaled");
                return new WatchdogOutcome("shutdown", false, TimeSpan.Zero, [], true);
            }

            if (index == parentIndex)
            {
                log("watchdog: launcher exited");
                return Rollback("launcher-exited", options, job, target, log);
            }

            if (index == targetIndex && target is not null)
            {
                if (!NativeMethods.GetExitCodeProcess(target, out uint exitCode))
                {
                    log("watchdog: target exited, exit code unavailable");
                    return Rollback("target-exited-unknown", options, job, target, log);
                }

                if (exitCode == 0)
                {
                    log("watchdog: target exited normally");
                    return new WatchdogOutcome("target-exited", false, TimeSpan.Zero, [], true);
                }

                log($"watchdog: target exited with code {exitCode}");
                return Rollback($"target-exited-{exitCode}", options, job, target, log);
            }

            if (index == heartbeatIndex)
            {
                continue;
            }

            throw new Win32Exception($"Unexpected wait result 0x{result:X8}.");
        }
    }

    private static WatchdogOutcome Rollback(
        string reason,
        WatchdogOptions options,
        JobObject? job,
        SafeProcessHandle? target,
        Action<string> log)
    {
        var rollback = Stopwatch.StartNew();
        var actions = new List<string>();
        var failures = new List<string>();

        if (File.Exists(options.JournalPath))
        {
            try
            {
                ResourceJournal journal = ResourceJournal.Load(options.JournalPath);
                JournalRestoreResult restore = journal.Restore();
                actions.AddRange(restore.Actions);
                failures.AddRange(restore.Failures);
                log($"watchdog: journal restored ({restore.Actions.Count} action(s), {restore.Failures.Count} failure(s))");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                failures.Add($"journal: {ex.Message}");
                log($"watchdog: journal restore failed: {ex.Message}");
            }
        }
        else
        {
            actions.Add("no journal to restore");
        }

        if (job is not null)
        {
            try
            {
                if (options.TerminateTargetOnRollback)
                {
                    job.Terminate(1);
                    actions.Add("terminated the governed job");
                }
                else
                {
                    job.ClearLimits();
                    actions.Add("cleared the governed job limits");
                }
            }
            catch (Win32Exception ex)
            {
                failures.Add($"job: {ex.Message}");
            }
        }
        else if (target is not null && options.TerminateTargetOnRollback)
        {
            try
            {
                if (!NativeMethods.TerminateProcess(target, 1))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "TerminateProcess failed.");
                }

                actions.Add("terminated the target process");
            }
            catch (Win32Exception ex)
            {
                failures.Add($"target: {ex.Message}");
            }
        }

        rollback.Stop();
        bool withinDeadline = rollback.ElapsedMilliseconds <= options.RollbackDeadlineMilliseconds;
        foreach (string failure in failures)
        {
            actions.Add($"failure: {failure}");
        }

        if (!withinDeadline)
        {
            actions.Add($"WARNING: rollback took {rollback.ElapsedMilliseconds} ms (deadline {options.RollbackDeadlineMilliseconds} ms)");
        }

        log($"watchdog: rollback '{reason}' finished in {rollback.ElapsedMilliseconds} ms (within deadline: {withinDeadline})");
        return new WatchdogOutcome(reason, true, rollback.Elapsed, actions, withinDeadline);
    }

    private static SafeProcessHandle? TryOpenProcess(int processId, bool required, Action<string> log)
    {
        IntPtr raw = NativeMethods.OpenProcess(
            ProcessAccessRights.Synchronize | ProcessAccessRights.QueryLimitedInformation,
            bInheritHandle: false,
            (uint)processId);

        if (raw == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            if (required)
            {
                throw new Win32Exception(error, $"OpenProcess({processId}) failed.");
            }

            log($"watchdog: cannot open process {processId}: {new Win32Exception(error).Message}");
            return null;
        }

        return new SafeProcessHandle(raw, ownsHandle: true);
    }

    private static JobObject? TryOpenJob(string? name, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return JobObject.Open(name);
        }
        catch (Win32Exception ex)
        {
            log($"watchdog: cannot open job '{name}': {ex.Message}");
            return null;
        }
    }

    private static EventWaitHandle? OpenEvent(string? name, bool required, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return EventWaitHandle.OpenExisting(name);
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            if (required)
            {
                throw new InvalidOperationException($"Required event '{name}' does not exist.");
            }

            log($"watchdog: event '{name}' does not exist");
            return null;
        }
    }

    private static int AddHandle(List<IntPtr> handles, SafeHandle? handle)
    {
        if (handle is null)
        {
            return -1;
        }

        handles.Add(handle.DangerousGetHandle());
        return handles.Count - 1;
    }

    private static int AddHandle(List<IntPtr> handles, EventWaitHandle? handle)
    {
        if (handle is null)
        {
            return -1;
        }

        handles.Add(handle.SafeWaitHandle.DangerousGetHandle());
        return handles.Count - 1;
    }
}
