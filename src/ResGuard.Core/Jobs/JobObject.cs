using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ResGuard.Core.Jobs;

/// <summary>
/// Owns a Windows Job Object handle. Limits set here apply to the assigned process and
/// to every descendant it creates, unless a descendant explicitly breaks away.
/// </summary>
public sealed class JobObject : IDisposable
{
    private readonly SafeJobHandle _handle;
    private bool _disposed;

    private JobObject(SafeJobHandle handle) => _handle = handle;

    public static JobObject Create(string? name = null)
    {
        IntPtr raw = NativeMethods.CreateJobObjectW(IntPtr.Zero, name);
        if (raw == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "CreateJobObjectW failed.");
        }

        return new JobObject(new SafeJobHandle(raw));
    }

    /// <summary>Opens an existing named job, e.g. from the watchdog process.</summary>
    public static JobObject Open(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        IntPtr raw = NativeMethods.OpenJobObjectW(
            JobAccessRights.Terminate | JobAccessRights.SetAttributes | JobAccessRights.Query,
            bInheritHandle: false,
            name);

        if (raw == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"OpenJobObjectW('{name}') failed.");
        }

        return new JobObject(new SafeJobHandle(raw));
    }

    public void ApplyLimits(JobLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ThrowIfDisposed();

        uint limitFlags = 0;
        var extended = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();

        if (limits.AffinityMask != UIntPtr.Zero)
        {
            extended.BasicLimitInformation.Affinity = limits.AffinityMask;
            limitFlags |= JobObjectLimitFlags.Affinity;
        }

        if (limits.JobMemoryLimitBytes > 0)
        {
            extended.JobMemoryLimit = checked((UIntPtr)(ulong)limits.JobMemoryLimitBytes);
            limitFlags |= JobObjectLimitFlags.JobMemory;
        }

        if (limits.ProcessMemoryLimitBytes > 0)
        {
            extended.ProcessMemoryLimit = checked((UIntPtr)(ulong)limits.ProcessMemoryLimitBytes);
            limitFlags |= JobObjectLimitFlags.ProcessMemory;
        }

        if (limits.KillOnJobClose)
        {
            limitFlags |= JobObjectLimitFlags.KillOnJobClose;
        }

        if (limits.DieOnUnhandledException)
        {
            limitFlags |= JobObjectLimitFlags.DieOnUnhandledException;
        }

        if (limits.PriorityClass != 0)
        {
            extended.BasicLimitInformation.PriorityClass = limits.PriorityClass;
            limitFlags |= JobObjectLimitFlags.PriorityClass;
        }

        extended.BasicLimitInformation.LimitFlags = limitFlags;
        SetInformation(JobObjectInfoType.ExtendedLimitInformation, extended);

        if (limits.CpuRateHundredths > 0)
        {
            var cpu = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
            {
                ControlFlags = CpuRateControlFlags.Enable | CpuRateControlFlags.HardCap,
                CpuRate = limits.CpuRateHundredths,
            };
            SetInformation(JobObjectInfoType.CpuRateControlInformation, cpu);
        }
    }

    /// <summary>Process IDs currently assigned to the job.</summary>
    public IReadOnlyList<int> GetProcessIds()
    {
        ThrowIfDisposed();

        int capacity = 64;
        while (true)
        {
            int size = (sizeof(int) * 2) + (capacity * IntPtr.Size);
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (!NativeMethods.QueryInformationJobObject(
                        _handle,
                        JobObjectInfoType.BasicProcessIdList,
                        buffer,
                        (uint)size,
                        IntPtr.Zero))
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "QueryInformationJobObject(BasicProcessIdList) failed.");
                }

                int assigned = Marshal.ReadInt32(buffer, 0);
                int listed = Marshal.ReadInt32(buffer, sizeof(int));
                if (assigned > capacity)
                {
                    capacity = assigned;
                    continue;
                }

                var ids = new List<int>(listed);
                for (int index = 0; index < listed; index++)
                {
                    IntPtr value = Marshal.ReadIntPtr(buffer, (sizeof(int) * 2) + (index * IntPtr.Size));
                    ids.Add(unchecked((int)value.ToInt64()));
                }

                return ids;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    /// <summary>
    /// Removes all limits owned by this job (affinity, CPU rate, memory) while leaving
    /// its processes running. Used when the launcher exits without kill-on-close.
    /// </summary>
    public void ClearLimits()
    {
        ThrowIfDisposed();

        var extended = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        extended.BasicLimitInformation.LimitFlags = 0;
        SetInformation(JobObjectInfoType.ExtendedLimitInformation, extended);

        var cpu = new JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { ControlFlags = 0, CpuRate = 0 };
        SetInformation(JobObjectInfoType.CpuRateControlInformation, cpu);
    }

    public void AssignProcess(SafeProcessHandle process)
    {
        ArgumentNullException.ThrowIfNull(process);
        ThrowIfDisposed();

        if (process.IsInvalid)
        {
            throw new ArgumentException("Process handle is invalid.", nameof(process));
        }

        if (!NativeMethods.AssignProcessToJobObject(_handle, process))
        {
            int error = Marshal.GetLastWin32Error();
            string hint = error == 5
                ? " Access denied: the target may already belong to a Job Object that does not allow nested jobs or breakaway."
                : string.Empty;
            throw new Win32Exception(error, $"AssignProcessToJobObject failed.{hint}");
        }
    }

    public void Terminate(uint exitCode = 1)
    {
        ThrowIfDisposed();
        if (!NativeMethods.TerminateJobObject(_handle, exitCode))
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "TerminateJobObject failed.");
        }
    }

    public JobSnapshot QuerySnapshot()
    {
        ThrowIfDisposed();

        JOBOBJECT_BASIC_ACCOUNTING_INFORMATION accounting =
            QueryInformation<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(JobObjectInfoType.BasicAccountingInformation);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION extended =
            QueryInformation<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(JobObjectInfoType.ExtendedLimitInformation);

        return new JobSnapshot(
            TimeSpan.FromTicks(accounting.TotalUserTime),
            TimeSpan.FromTicks(accounting.TotalKernelTime),
            accounting.TotalProcesses,
            accounting.ActiveProcesses,
            accounting.TotalTerminatedProcesses,
            extended.PeakJobMemoryUsed.ToUInt64(),
            extended.PeakProcessMemoryUsed.ToUInt64());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handle.Dispose();
    }

    private void SetInformation<T>(JobObjectInfoType infoType, T value)
        where T : struct
    {
        int size = Marshal.SizeOf<T>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(value, buffer, fDeleteOld: false);
            if (!NativeMethods.SetInformationJobObject(_handle, infoType, buffer, (uint)size))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    $"SetInformationJobObject({infoType}) failed.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private T QueryInformation<T>(JobObjectInfoType infoType)
        where T : struct
    {
        int size = Marshal.SizeOf<T>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!NativeMethods.QueryInformationJobObject(_handle, infoType, buffer, (uint)size, IntPtr.Zero))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    $"QueryInformationJobObject({infoType}) failed.");
            }

            return Marshal.PtrToStructure<T>(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
