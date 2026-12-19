namespace ResGuard.Core.Graphics;

/// <summary>
/// Packs overlay opacity and corner into SharedState.reserved while preserving
/// the low-byte hook diagnostics.
/// </summary>
public static class OverlayStyle
{
    public const uint DiagnosticsMask = 0xFF;
    private const int OpacityShift = 8;
    private const int CornerShift = 16;
    private const uint OpacityMask = 0xFFu << OpacityShift;
    private const uint CornerMask = 0x3u << CornerShift;

    public static uint Pack(uint reserved, uint opacity, uint corner)
    {
        uint updated = reserved & ~OpacityMask & ~CornerMask;
        updated |= (opacity & 0xFF) << OpacityShift;
        updated |= (corner & 0x3) << CornerShift;
        return updated;
    }

    public static uint Opacity(uint reserved) => (reserved & OpacityMask) >> OpacityShift;

    public static uint Corner(uint reserved) => (reserved & CornerMask) >> CornerShift;
}
