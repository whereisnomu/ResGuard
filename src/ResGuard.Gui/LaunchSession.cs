using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;
using ResGuard.Core.Watchdog;

namespace ResGuard.Gui;

/// <summary>
/// One governed target plus its watchdog process and heartbeat.
/// </summary>
internal sealed class LaunchSession : IDisposable
{
    private readonly LaunchResult _result;
    private readonly Process? _watchdog;
    private readonly EventWaitHandle _heartbeat;
    private readonly EventWaitHandle _shutdown;
    private readonly Timer _heartbeatTimer;
    private readonly string _journalPath;
    private readonly string _jobName;
    private bool _stopped;

    private LaunchSession(
        LaunchResult result,
        Process? watchdog,
        EventWaitHandle heartbeat,
        EventWaitHandle shutdown,
        Timer heartbeatTimer,
        string journalPath,
        string jobName)
    {
        _result = result;
        _watchdog = watchdog;
        _heartbeat = heartbeat;
        _shutdown = shutdown;
        _heartbeatTimer = heartbeatTimer;
        _journalPath = journalPath;
        _jobName = jobName;
    }

    public int ProcessId => _result.ProcessId;

    public string ExecutablePath => _result.ExecutablePath;

    public string JobName => _jobName;

    public bool IsStopped => _stopped;

    public int? WatchdogProcessId => _watchdog?.Id;

    public bool IsWatchdogRunning
    {
        get
        {
            try
            {
                return _watchdog is { HasExited: false };
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    public bool HasExited => _result.HasExited;

    public int ExitCode => _result.ExitCode;

    public void WaitForExit() => _result.WaitForExit();

    public JobSnapshot Snapshot() => _result.Snapshot();

    public long JobMemoryLimitBytes => _result.JobMemoryLimitBytes;

    public IReadOnlyList<int> ProcessIds() => _result.Job.GetProcessIds();

    /// <summary>Adds a captured setting to the watchdog journal before it is changed.</summary>
    public void AppendJournal(RegistryValueSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ResourceJournal journal = ResourceJournal.Load(_journalPath);
        journal = journal with
        {
            RegistryValues = [.. journal.RegistryValues, snapshot],
        };
        journal.Save(_journalPath);
    }

    public static LaunchSession Start(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        string jobName = $"ResGuard.Job.{Guid.NewGuid():N}";
        LaunchResult result = ProcessLauncher.Start(plan with
        {
            Options = plan.Options with { JobName = jobName },
        });

        return Create(result, jobName, terminateOnRollback: true);
    }

    public static LaunchSession Attach(int processId, LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string jobName = $"ResGuard.Job.{Guid.NewGuid():N}";
        LaunchResult result = ProcessLauncher.Attach(processId, options with { JobName = jobName });

        return Create(result, jobName, terminateOnRollback: options.KillOnJobClose);
    }

    private static LaunchSession Create(LaunchResult result, string jobName, bool terminateOnRollback)
    {
        string sessionId = Guid.NewGuid().ToString("N");
        string journalPath = Path.Combine(Path.GetTempPath(), "ResGuard", $"journal-{sessionId}.json");
        EventWaitHandle? heartbeat = null;
        EventWaitHandle? shutdown = null;
        Process? watchdog = null;
        Timer? timer = null;

        try
        {
            string heartbeatName = $"ResGuard.Heartbeat.{sessionId}";
            string shutdownName = $"ResGuard.Shutdown.{sessionId}";
            heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, heartbeatName);
            shutdown = new EventWaitHandle(false, EventResetMode.ManualReset, shutdownName);

            new ResourceJournal
            {
                JobName = jobName,
                TargetProcessId = result.ProcessId,
                TerminateTargetOnRollback = terminateOnRollback,
            }.Save(journalPath);

            var startInfo = new ProcessStartInfo(SelfPath.Resolve())
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("--watchdog");
            startInfo.ArgumentList.Add("--parent-pid");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--target-pid");
            startInfo.ArgumentList.Add(result.ProcessId.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--job-name");
            startInfo.ArgumentList.Add(jobName);
            startInfo.ArgumentList.Add("--journal");
            startInfo.ArgumentList.Add(journalPath);
            startInfo.ArgumentList.Add("--heartbeat");
            startInfo.ArgumentList.Add(heartbeatName);
            startInfo.ArgumentList.Add("--shutdown");
            startInfo.ArgumentList.Add(shutdownName);
            startInfo.ArgumentList.Add("--heartbeat-timeout");
            startInfo.ArgumentList.Add("1000");
            startInfo.ArgumentList.Add("--deadline");
            startInfo.ArgumentList.Add("1000");
            if (!terminateOnRollback)
            {
                startInfo.ArgumentList.Add("--keep-target");
            }

            watchdog = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start the watchdog process.");
            timer = new Timer(_ => SignalHeartbeat(heartbeat), null, 0, 200);

            return new LaunchSession(result, watchdog, heartbeat, shutdown, timer, journalPath, jobName);
        }
        catch
        {
            timer?.Dispose();
            TryKill(watchdog);
            heartbeat?.Dispose();
            shutdown?.Dispose();
            File.Delete(journalPath);
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Stops the watchdog, then either terminates the governed tree or releases its limits.
    /// Disposing the job handle while kill-on-close is set terminates the tree, so callers
    /// must pass <paramref name="terminateTarget"/> = true in that mode.
    /// </summary>
    public void Stop(bool terminateTarget)
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        _heartbeatTimer.Dispose();
        try
        {
            _shutdown.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            if (terminateTarget)
            {
                if (!_result.HasExited)
                {
                    _result.Terminate(130);
                }
            }
            else
            {
                _result.ReleaseLimits();
            }
        }
        catch (Win32Exception)
        {
            // The job may already be gone; cleanup below is still valid.
        }
        catch (ObjectDisposedException)
        {
        }

        if (_watchdog is not null)
        {
            try
            {
                if (!_watchdog.WaitForExit(2000))
                {
                    _watchdog.Kill();
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (Win32Exception)
            {
            }
        }

        _result.Dispose();
        File.Delete(_journalPath);
        _heartbeat.Dispose();
        _shutdown.Dispose();
    }

    public void Dispose()
    {
        Stop(terminateTarget: false);
        _watchdog?.Dispose();
    }

    private static void SignalHeartbeat(EventWaitHandle heartbeat)
    {
        try
        {
            heartbeat.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void TryKill(Process? process)
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
    }
}
