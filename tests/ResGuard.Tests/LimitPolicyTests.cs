using ResGuard.Core.Validation;

namespace ResGuard.Tests;

internal static class LimitPolicyTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("policy: minimum CPU percent scales with selected cores", () =>
        {
            Assert.Equal(5.0, LimitPolicy.MinimumCpuPercentOfSelectedCores(1));
            Assert.Equal(2.5, LimitPolicy.MinimumCpuPercentOfSelectedCores(2));
            Assert.Equal(0.3125, LimitPolicy.MinimumCpuPercentOfSelectedCores(16));
        });

        runner.Run("policy: CPU percent converts to Windows hundredths of a percent", () =>
        {
            Assert.Equal(1250u, LimitPolicy.ToWindowsCpuRate(100, 2, 16));
            Assert.Equal(625u, LimitPolicy.ToWindowsCpuRate(50, 2, 16));
            Assert.Equal(10_000u, LimitPolicy.ToWindowsCpuRate(100, 16, 16));
            Assert.Equal(1u, LimitPolicy.ToWindowsCpuRate(0.01, 16, 16));
        });

        runner.Run("policy: effective percent reverses the rate conversion", () =>
        {
            Assert.Equal(100.0, LimitPolicy.EffectivePercentOfSelectedCores(1250, 2, 16));
            Assert.Equal(50.0, LimitPolicy.EffectivePercentOfSelectedCores(625, 2, 16));
        });

        runner.Run("policy: affinity mask uses bit positions of the selected cores", () =>
        {
            Assert.Equal(5UL, LimitPolicy.BuildAffinityMask([0, 2], 4).ToUInt64());
            Assert.Equal(0xFUL, LimitPolicy.BuildAffinityMask([0, 1, 2, 3], 8).ToUInt64());
            Assert.Equal(1UL << 63, LimitPolicy.BuildAffinityMask([63], 64).ToUInt64());
        });

        runner.Run("policy: affinity mask rejects duplicates and out-of-range cores", () =>
        {
            Assert.Throws<ArgumentException>(() => LimitPolicy.BuildAffinityMask([0, 0], 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => LimitPolicy.BuildAffinityMask([4], 4));
            Assert.Throws<ArgumentException>(() => LimitPolicy.BuildAffinityMask([], 4));
        });

        runner.Run("policy: RAM is converted with checked math", () =>
        {
            Assert.Equal(536_870_912UL, LimitPolicy.RamMegabytesToBytes(512));
        });
    }
}
