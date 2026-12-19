namespace ResGuard.Core.Sessions;

public enum VramBudgetAction
{
    None,
    Reduce,
    Restore,
}

/// <summary>Hysteresis for the VRAM soft budget: reduce FPS above it, restore below it.</summary>
public static class VramBudget
{
    public const uint MinimumThrottledFps = 10;

    public static VramBudgetAction Evaluate(ulong usedMegabytes, ulong limitMegabytes, bool throttled)
    {
        if (limitMegabytes == 0)
        {
            return VramBudgetAction.None;
        }

        if (usedMegabytes > limitMegabytes)
        {
            return throttled ? VramBudgetAction.None : VramBudgetAction.Reduce;
        }

        return throttled ? VramBudgetAction.Restore : VramBudgetAction.None;
    }

    /// <summary>Halves the target FPS with a floor; 0 (monitoring only) stays 0.</summary>
    public static uint Reduce(uint targetFps) =>
        targetFps == 0 ? 0 : Math.Max(MinimumThrottledFps, targetFps / 2);
}
