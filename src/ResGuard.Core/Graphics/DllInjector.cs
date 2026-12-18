using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace ResGuard.Core.Graphics;

/// <summary>
/// Classic LoadLibraryW remote-thread injection with x64/architecture checks and a
/// fail-closed anti-cheat guard. Never injects into system or anti-cheat processes.
/// </summary>
public static class DllInjector
{
    private const uint ProcessCreateThread = 0x0002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessVmRead = 0x0010;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 258;
    private const ushort ImageFileMachineUnknown = 0;
    private const ushort ImageFileMachineAmd64 = 0x8664;
    private const uint InjectionTimeoutMilliseconds = 10_000;

    public static IntPtr Inject(int processId, string dllPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dllPath);

        if (processId == Environment.ProcessId)
        {
            throw new InvalidOperationException("Refusing to inject into the current process.");
        }

        string fullDllPath = Path.GetFullPath(dllPath);
        if (!File.Exists(fullDllPath))
        {
            throw new FileNotFoundException($"Hook DLL was not found: {fullDllPath}", fullDllPath);
        }

        AntiCheatReport report = AntiCheatDetector.Inspect(processId);
        if (report.IsProtected || report.InspectionFailed)
        {
            throw new InvalidOperationException($"Injection refused: {report.Reason}.");
        }

        IntPtr process = GraphicsNativeMethods.OpenProcess(
            ProcessCreateThread | ProcessQueryLimitedInformation | ProcessVmOperation |
            ProcessVmWrite | ProcessVmRead,
            bInheritHandle: false,
            (uint)processId);
        if (process == IntPtr.Zero)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                $"OpenProcess({processId}) failed.");
        }

        IntPtr remoteBuffer = IntPtr.Zero;
        IntPtr remoteThread = IntPtr.Zero;
        try
        {
            EnsureX64Target(process);

            byte[] payload = Encoding.Unicode.GetBytes(fullDllPath + '\0');
            remoteBuffer = GraphicsNativeMethods.VirtualAllocEx(
                process,
                IntPtr.Zero,
                (nuint)payload.Length,
                MemCommit | MemReserve,
                PageReadWrite);
            if (remoteBuffer == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualAllocEx failed.");
            }

            if (!GraphicsNativeMethods.WriteProcessMemory(
                    process, remoteBuffer, payload, (nuint)payload.Length, out nuint written) ||
                written != (nuint)payload.Length)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory failed.");
            }

            IntPtr loadLibrary = GraphicsNativeMethods.GetProcAddress(
                GraphicsNativeMethods.GetModuleHandleW("kernel32.dll"),
                "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetProcAddress(LoadLibraryW) failed.");
            }

            remoteThread = GraphicsNativeMethods.CreateRemoteThread(
                process,
                IntPtr.Zero,
                0,
                loadLibrary,
                remoteBuffer,
                0,
                out _);
            if (remoteThread == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateRemoteThread failed.");
            }

            uint wait = GraphicsNativeMethods.WaitForSingleObject(remoteThread, InjectionTimeoutMilliseconds);
            if (wait == WaitTimeout)
            {
                throw new TimeoutException("LoadLibraryW did not finish within 10 seconds.");
            }

            if (wait != WaitObject0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Waiting for the remote thread failed.");
            }

            if (!GraphicsNativeMethods.GetExitCodeThread(remoteThread, out uint moduleBase))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetExitCodeThread failed.");
            }

            if (moduleBase == 0)
            {
                throw new InvalidOperationException(
                    "LoadLibraryW failed in the target process: the DLL or one of its dependencies is missing.");
            }

            return new IntPtr(moduleBase);
        }
        finally
        {
            if (remoteThread != IntPtr.Zero)
            {
                GraphicsNativeMethods.CloseHandle(remoteThread);
            }

            if (remoteBuffer != IntPtr.Zero)
            {
                GraphicsNativeMethods.VirtualFreeEx(process, remoteBuffer, 0, MemRelease);
            }

            GraphicsNativeMethods.CloseHandle(process);
        }
    }

    private static void EnsureX64Target(IntPtr process)
    {
        if (!GraphicsNativeMethods.IsWow64Process2(process, out ushort processMachine, out ushort nativeMachine))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "IsWow64Process2 failed.");
        }

        if (processMachine != ImageFileMachineUnknown)
        {
            throw new NotSupportedException(
                "The target is a 32-bit process; the ResGuard hook is x64 only.");
        }

        if (nativeMachine != ImageFileMachineAmd64)
        {
            throw new NotSupportedException(
                $"Target architecture 0x{nativeMachine:X4} is not supported; the hook is x64 only.");
        }
    }
}
