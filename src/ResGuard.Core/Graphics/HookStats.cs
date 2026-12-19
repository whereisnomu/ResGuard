namespace ResGuard.Core.Graphics;

/// <summary>Snapshot read from the hook DLL's shared memory.</summary>
public sealed record HookStats(
    HookStatus Status,
    bool LimiterEnabled,
    bool OverlayEnabled,
    uint TargetFps,
    double MeasuredFps,
    ulong FrameCount,
    ulong VramUsedBytes,
    ulong VramBudgetBytes,
    uint AdapterLuidLow,
    uint AdapterLuidHigh,
    uint Diagnostics)
{
    public double VramUsedMegabytes => VramUsedBytes / (1024.0 * 1024.0);

    public double VramBudgetMegabytes => VramBudgetBytes / (1024.0 * 1024.0);
}
