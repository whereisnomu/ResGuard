using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Graphics;

/// <summary>Control channel over the shared memory created by ResGuard.Hook.dll.</summary>
public sealed class HookChannel : IDisposable
{
    private static readonly int FlagsOffset = (int)Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.Flags));
    private static readonly int TargetFpsOffset = (int)Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.TargetFps));
    private static readonly int ReservedOffset = (int)Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.Reserved));
    private const uint OpacityMask = 0xFFu << (int)HookProtocol.OverlayOpacityShift;
    private const uint CornerMask = 0x3u << (int)HookProtocol.OverlayCornerShift;

    private readonly MemoryMappedFile _mapping;
    private readonly MemoryMappedViewAccessor _view;
    private bool _disposed;

    private HookChannel(MemoryMappedFile mapping, MemoryMappedViewAccessor view)
    {
        _mapping = mapping;
        _view = view;
    }

    public static HookChannel Open(int processId, TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);

        string name = HookProtocol.SharedMemoryName(processId);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
                MemoryMappedViewAccessor view = mapping.CreateViewAccessor(
                    0, HookProtocol.SharedStateSize, MemoryMappedFileAccess.ReadWrite);
                var channel = new HookChannel(mapping, view);
                HookSharedStateNative state = channel.ReadNative();
                if (state.Magic == HookProtocol.Magic &&
                    state.Version == HookProtocol.Version &&
                    state.Status is (uint)HookStatus.Ready or (uint)HookStatus.HookFailed)
                {
                    return channel;
                }

                channel.Dispose();
            }
            catch (FileNotFoundException)
            {
                // The injected DLL has not created the mapping yet.
            }

            if (elapsed.Elapsed >= timeout)
            {
                throw new TimeoutException(
                    $"Shared memory '{name}' was not ready within {timeout.TotalSeconds:0.#} s.");
            }

            Thread.Sleep(50);
        }
    }

    public HookStats Read()
    {
        HookSharedStateNative state = ReadNative();
        return new HookStats(
            (HookStatus)state.Status,
            (state.Flags & HookProtocol.FlagLimiterEnabled) != 0,
            state.TargetFps,
            state.MeasuredFpsX100 / 100.0,
            state.FrameCount,
            state.VramUsedBytes,
            state.VramBudgetBytes,
            state.AdapterLuidLow,
            state.AdapterLuidHigh,
            state.Reserved);
    }

    public uint TargetFps
    {
        get => ReadNative().TargetFps;
        set => WriteUInt32(TargetFpsOffset, value);
    }

    public bool LimiterEnabled
    {
        get => (ReadNative().Flags & HookProtocol.FlagLimiterEnabled) != 0;
        set
        {
            uint flags = ReadNative().Flags;
            flags = value
                ? flags | HookProtocol.FlagLimiterEnabled
                : flags & ~HookProtocol.FlagLimiterEnabled;
            WriteUInt32(FlagsOffset, flags);
        }
    }

    public bool OverlayEnabled
    {
        get => (ReadNative().Flags & HookProtocol.FlagOverlayEnabled) != 0;
        set
        {
            uint flags = ReadNative().Flags;
            flags = value
                ? flags | HookProtocol.FlagOverlayEnabled
                : flags & ~HookProtocol.FlagOverlayEnabled;
            WriteUInt32(FlagsOffset, flags);
        }
    }

    /// <summary>0..255; 0 means the overlay uses its default opacity.</summary>
    public uint OverlayOpacity
    {
        get => (ReadUInt32(ReservedOffset) & OpacityMask) >> (int)HookProtocol.OverlayOpacityShift;
        set => WriteReservedBits(OpacityMask, (value & 0xFF) << (int)HookProtocol.OverlayOpacityShift);
    }

    /// <summary>0 = top-right, 1 = top-left, 2 = bottom-right, 3 = bottom-left.</summary>
    public uint OverlayCorner
    {
        get => (ReadUInt32(ReservedOffset) & CornerMask) >> (int)HookProtocol.OverlayCornerShift;
        set => WriteReservedBits(CornerMask, (value & 0x3) << (int)HookProtocol.OverlayCornerShift);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _view.Dispose();
        _mapping.Dispose();
    }

    private HookSharedStateNative ReadNative()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _view.Read(0, out HookSharedStateNative state);
        return state;
    }

    private void WriteUInt32(int offset, uint value)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _view.Write(offset, value);
    }

    private uint ReadUInt32(int offset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _view.ReadUInt32(offset);
    }

    private void WriteReservedBits(uint mask, uint value)
    {
        uint current = ReadUInt32(ReservedOffset);
        uint updated = (current & ~mask) | (value & mask);
        WriteUInt32(ReservedOffset, updated);
    }
}
