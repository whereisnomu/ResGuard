using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ResGuard.Core.Graphics;
using ResGuard.Core.Jobs;

namespace ResGuard.Core.Launch;

public static class ProcessLauncher
{
    /// <summary>
    /// Creates the target suspended, assigns it to a fully configured Job Object,
    /// and only then resumes it. On any failure the target and the job are terminated.
    /// </summary>
    public static LaunchResult Start(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var job = JobObject.Create(plan.Options.JobName);
        try
        {
            job.ApplyLimits(plan.Limits);
        }
        catch
        {
            job.Dispose();
            throw;
        }

        var startupInfo = new STARTUPINFO
        {
            cb = (uint)Marshal.SizeOf<STARTUPINFO>(),
        };

        string commandLine = BuildCommandLine(plan.Options.ExecutablePath, plan.Options.Arguments);

        uint creationFlags = ProcessCreationFlags.Suspended | ProcessCreationFlags.UnicodeEnvironment;
        if (plan.Options.CreateNewConsole)
        {
            creationFlags |= ProcessCreationFlags.NewConsole;
        }

        PROCESS_INFORMATION processInformation = default;
        bool created;
        IntPtr commandLineBuffer = Marshal.StringToHGlobalUni(commandLine);
        try
        {
            created = NativeMethods.CreateProcessW(
                plan.Options.ExecutablePath,
                commandLineBuffer,
                IntPtr.Zero,
                IntPtr.Zero,
                bInheritHandles: false,
                creationFlags,
                IntPtr.Zero,
                plan.Options.WorkingDirectory,
                ref startupInfo,
                out processInformation);
        }
        finally
        {
            Marshal.FreeHGlobal(commandLineBuffer);
        }

        if (!created)
        {
            int error = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(
                error,
                $"CreateProcessW failed for '{plan.Options.ExecutablePath}'.");
        }

        var processHandle = new SafeProcessHandle(processInformation.hProcess, ownsHandle: true);
        try
        {
            job.AssignProcess(processHandle);

            uint previousSuspendCount = NativeMethods.ResumeThread(processInformation.hThread);
            if (previousSuspendCount == uint.MaxValue)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ResumeThread failed.");
            }

            return new LaunchResult(job, processHandle, (int)processInformation.dwProcessId, plan.Options.ExecutablePath, plan.JobMemoryLimitBytes);
        }
        catch
        {
            NativeMethods.TerminateProcess(processHandle, 1);
            try
            {
                job.Terminate(1);
            }
            catch (Win32Exception)
            {
                // Best-effort cleanup: the original failure is more useful.
            }

            processHandle.Dispose();
            job.Dispose();
            throw;
        }
        finally
        {
            if (processInformation.hThread != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(processInformation.hThread);
            }
        }
    }

    public static LaunchResult Start(LaunchOptions options) => Start(LaunchPlan.Create(options));

    /// <summary>
    /// Attaches to an already running process and assigns it (plus children created after
    /// the attach) to a new Job Object. Existing children are not retroactively enrolled.
    /// </summary>
    public static LaunchResult Attach(int processId, LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);

        if (processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("Refusing to attach to the current process.");
        }

        AntiCheatReport report = AntiCheatDetector.Inspect(processId);
        if (report.IsProtected || report.InspectionFailed)
        {
            throw new InvalidOperationException($"Attach refused: {report.Reason}.");
        }

        IntPtr raw = NativeMethods.OpenProcess(
            ProcessAccessRights.SetQuota | ProcessAccessRights.Terminate |
            ProcessAccessRights.QueryLimitedInformation | ProcessAccessRights.Synchronize,
            bInheritHandle: false,
            (uint)processId);

        if (raw == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"OpenProcess({processId}) failed.");
        }

        var processHandle = new SafeProcessHandle(raw, ownsHandle: true);
        try
        {
            string executablePath = GetExecutablePath(processHandle);
            LaunchPlan plan = LaunchPlan.Create(options with { ExecutablePath = executablePath });

            JobObject job = JobObject.Create(plan.Options.JobName);
            try
            {
                job.ApplyLimits(plan.Limits);
                job.AssignProcess(processHandle);
            }
            catch
            {
                try
                {
                    job.ClearLimits();
                }
                catch (Win32Exception)
                {
                    // Best effort: never let cleanup hide the original failure.
                }

                job.Dispose();
                throw;
            }

            return new LaunchResult(job, processHandle, processId, executablePath, plan.JobMemoryLimitBytes);
        }
        catch
        {
            processHandle.Dispose();
            throw;
        }
    }

    private static string GetExecutablePath(SafeProcessHandle process)
    {
        const int capacity = 32_768;
        IntPtr buffer = Marshal.AllocHGlobal(capacity * sizeof(char));
        try
        {
            uint size = capacity;
            if (!NativeMethods.QueryFullProcessImageNameW(process, 0, buffer, ref size))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "QueryFullProcessImageNameW failed.");
            }

            return Marshal.PtrToStringUni(buffer, (int)size)
                ?? throw new InvalidOperationException("The target process path is empty.");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static string BuildCommandLine(string executablePath, IReadOnlyList<string> arguments)
    {
        var builder = new StringBuilder();
        builder.Append(QuoteArgument(executablePath));
        foreach (string argument in arguments)
        {
            builder.Append(' ').Append(QuoteArgument(argument));
        }

        return builder.ToString();
    }

    /// <summary>Quotes one argument using the CommandLineToArgvW rules.</summary>
    public static string QuoteArgument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        int backslashes = 0;
        foreach (char character in value)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
            }
            else
            {
                builder.Append('\\', backslashes);
                builder.Append(character);
            }

            backslashes = 0;
        }

        builder.Append('\\', backslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }
}
