using System.Runtime.InteropServices;

namespace ResGuard.Core.Jobs;

internal enum JobObjectInfoType
{
    BasicAccountingInformation = 1,
    BasicLimitInformation = 2,
    BasicProcessIdList = 3,
    BasicUIRestrictions = 4,
    SecurityLimitInformation = 5,
    EndOfJobTimeInformation = 6,
    AssociateCompletionPortInformation = 7,
    BasicAndIoAccountingInformation = 8,
    ExtendedLimitInformation = 9,
    CpuRateControlInformation = 15,
}

internal static class JobObjectLimitFlags
{
    internal const uint ActiveProcess = 0x0000_0008;
    internal const uint Affinity = 0x0000_0010;
    internal const uint PriorityClass = 0x0000_0020;
    internal const uint ProcessMemory = 0x0000_0100;
    internal const uint JobMemory = 0x0000_0200;
    internal const uint DieOnUnhandledException = 0x0000_0400;
    internal const uint KillOnJobClose = 0x0000_2000;
}

internal static class JobAccessRights
{
    internal const uint AssignProcess = 0x0000_0001;
    internal const uint SetAttributes = 0x0000_0002;
    internal const uint Query = 0x0000_0004;
    internal const uint Terminate = 0x0000_0008;
}

internal static class ProcessAccessRights
{
    internal const uint Terminate = 0x0000_0001;
    internal const uint QueryLimitedInformation = 0x0000_1000;
    internal const uint SetQuota = 0x0000_0100;
    internal const uint Synchronize = 0x0010_0000;
}

internal static class CpuRateControlFlags
{
    internal const uint Enable = 0x0000_0001;
    internal const uint HardCap = 0x0000_0004;
}

internal static class JobIoRateControlFlags
{
    internal const uint Enable = 0x0000_0001;
}

internal static class ProcessCreationFlags
{
    internal const uint Suspended = 0x0000_0004;
    internal const uint NewConsole = 0x0000_0010;
    internal const uint UnicodeEnvironment = 0x0000_0400;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_BASIC_LIMIT_INFORMATION
{
    internal long PerProcessUserTimeLimit;
    internal long PerJobUserTimeLimit;
    internal uint LimitFlags;
    internal UIntPtr MinimumWorkingSetSize;
    internal UIntPtr MaximumWorkingSetSize;
    internal uint ActiveProcessLimit;
    internal UIntPtr Affinity;
    internal uint PriorityClass;
    internal uint SchedulingClass;
}

[StructLayout(LayoutKind.Sequential)]
internal struct IO_COUNTERS
{
    internal ulong ReadOperationCount;
    internal ulong WriteOperationCount;
    internal ulong OtherOperationCount;
    internal ulong ReadTransferCount;
    internal ulong WriteTransferCount;
    internal ulong OtherTransferCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
{
    internal JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
    internal IO_COUNTERS IoInfo;
    internal UIntPtr ProcessMemoryLimit;
    internal UIntPtr JobMemoryLimit;
    internal UIntPtr PeakProcessMemoryUsed;
    internal UIntPtr PeakJobMemoryUsed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION
{
    internal uint ControlFlags;
    internal uint CpuRate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_IO_RATE_CONTROL_INFORMATION
{
    internal long MaxIops;
    internal long MaxBandwidth;
    internal long ReservationIops;
    internal IntPtr VolumeName;
    internal uint BaseIoSize;
    internal uint ControlFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct JOBOBJECT_BASIC_ACCOUNTING_INFORMATION
{
    internal long TotalUserTime;
    internal long TotalKernelTime;
    internal long ThisPeriodTotalUserTime;
    internal long ThisPeriodTotalKernelTime;
    internal uint TotalPageFaultCount;
    internal uint TotalProcesses;
    internal uint ActiveProcesses;
    internal uint TotalTerminatedProcesses;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct STARTUPINFO
{
    internal uint cb;
    internal IntPtr lpReserved;
    internal IntPtr lpDesktop;
    internal IntPtr lpTitle;
    internal uint dwX;
    internal uint dwY;
    internal uint dwXSize;
    internal uint dwYSize;
    internal uint dwXCountChars;
    internal uint dwYCountChars;
    internal uint dwFillAttribute;
    internal uint dwFlags;
    internal ushort wShowWindow;
    internal ushort cbReserved2;
    internal IntPtr lpReserved2;
    internal IntPtr hStdInput;
    internal IntPtr hStdOutput;
    internal IntPtr hStdError;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROCESS_INFORMATION
{
    internal IntPtr hProcess;
    internal IntPtr hThread;
    internal uint dwProcessId;
    internal uint dwThreadId;
}
