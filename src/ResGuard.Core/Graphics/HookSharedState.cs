using System.Runtime.InteropServices;

namespace ResGuard.Core.Graphics;

/// <summary>Mirror of native SharedState in shared_state.h. Layout is verified by tests.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct HookSharedStateNative
{
    public uint Magic;
    public uint Version;
    public uint Size;
    public uint Flags;
    public uint TargetFps;
    public uint MeasuredFpsX100;
    public ulong FrameCount;
    public long LastFrameQpc;
    public ulong VramUsedBytes;
    public ulong VramBudgetBytes;
    public uint AdapterLuidLow;
    public uint AdapterLuidHigh;
    public uint Status;
    public uint Reserved;
}

public enum HookStatus : uint
{
    Initializing = 0,
    Ready = 1,
    HookFailed = 2,
    SharedMemoryFailed = 3,
}

public static class HookProtocol
{
    public const uint Magic = 0x52475344;
    public const uint Version = 1;
    public const int SharedStateSize = 72;
    public const uint FlagLimiterEnabled = 1u << 0;
    public const uint FlagOverlayEnabled = 1u << 1;

    /// <summary>Low byte of SharedState.reserved holds installed-hook diagnostics.</summary>
    public const uint DiagnosticsMask = 0xFF;
    public const int OverlayOpacityShift = 8;
    public const int OverlayCornerShift = 16;

    public static string SharedMemoryName(int processId) => $@"Local\ResGuard.Hook.{processId}";
}
