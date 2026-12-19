using ResGuard.Core.Jobs;
using ResGuard.Core.Sessions;

namespace ResGuard.Tests;

internal static class VramDiskTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("VRAM budget: hysteresis around the limit", () =>
        {
            Assert.Equal(VramBudgetAction.Reduce, VramBudget.Evaluate(500, 400, throttled: false));
            Assert.Equal(VramBudgetAction.None, VramBudget.Evaluate(500, 400, throttled: true));
            Assert.Equal(VramBudgetAction.Restore, VramBudget.Evaluate(300, 400, throttled: true));
            Assert.Equal(VramBudgetAction.None, VramBudget.Evaluate(300, 400, throttled: false));
            Assert.Equal(VramBudgetAction.None, VramBudget.Evaluate(500, 0, throttled: false));
        });

        runner.Run("VRAM budget: halves FPS with a floor", () =>
        {
            Assert.Equal(30u, VramBudget.Reduce(60));
            Assert.Equal(10u, VramBudget.Reduce(15));
            Assert.Equal(10u, VramBudget.Reduce(10));
            Assert.Equal(0u, VramBudget.Reduce(0));
        });

        runner.Run("disk limit: builds a volume-scoped job limit", () =>
        {
            JobIoLimits? limits = DiskLimit.Create(@"C:\Windows\System32\cmd.exe", 5, 100);
            Assert.True(limits is not null, "Limits should be created.");
            Assert.Equal(@"C:\", limits!.VolumeName!);
            Assert.Equal(5L * 1024 * 1024, limits.MaxBandwidthBytesPerSecond);
            Assert.Equal(100L, limits.MaxIops);

            Assert.True(DiskLimit.Create(@"C:\x.exe", 0, 0) is null, "No limits means null.");
            Assert.Throws<OverflowException>(() => DiskLimit.Create(@"C:\x.exe", ulong.MaxValue, 0));
        });
    }
}
