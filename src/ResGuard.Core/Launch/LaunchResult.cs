using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ResGuard.Core.Jobs;

namespace ResGuard.Core.Launch;

/// <summary>An owned target process inside its Job Object.</summary>
public sealed class LaunchResult : IDisposable
{
    private const uint Infinite = 0xFFFF_FFFF;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 258;

    private readonly SafeProcessHandle _process;
    private bool _disposed;

    internal LaunchResult(JobObject job, SafeProcessHandle process, int processId, string executablePath, long jobMemoryLimitBytes)
    {
        Job = job;
        _process = process;
        ProcessId = processId;
        ExecutablePath = executablePath;
        JobMemoryLimitBytes = jobMemoryLimitBytes;
    }

    public int ProcessId { get; }

    public string ExecutablePath { get; }

    /// <summary>Job memory limit in bytes; zero when unlimited.</summary>
    public long JobMemoryLimitBytes { get; }

    public JobObject Job { get; }

    public bool HasExited => Wait(0);

    public bool WaitForExit() => Wait(Infinite);

    public bool WaitForExit(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be non-negative.");
        }

        double milliseconds = Math.Ceiling(timeout.TotalMilliseconds);
        uint waitMilliseconds = milliseconds >= Infinite - 1 ? Infinite - 1 : (uint)milliseconds;
        return Wait(waitMilliseconds);
    }

    public int ExitCode
    {
        get
        {
            ThrowIfDisposed();
            if (!NativeMethods.GetExitCodeProcess(_process, out uint code))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetExitCodeProcess failed.");
            }

            return unchecked((int)code);
        }
    }

    public JobSnapshot Snapshot() => Job.QuerySnapshot();

    public void Terminate(uint exitCode = 1) => Job.Terminate(exitCode);

    /// <summary>Drops the limits but leaves the target running.</summary>
    public void ReleaseLimits() => Job.ClearLimits();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _process.Dispose();
        Job.Dispose();
    }

    private bool Wait(uint milliseconds)
    {
        ThrowIfDisposed();
        uint result = NativeMethods.WaitForSingleObject(_process, milliseconds);
        return result switch
        {
            WaitObject0 => true,
            WaitTimeout => false,
            _ => throw new Win32Exception(Marshal.GetLastWin32Error(), "WaitForSingleObject failed."),
        };
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
