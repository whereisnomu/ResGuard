using ResGuard.Core.Calibration;
using ResGuard.Core.Presets;

namespace ResGuard.Tests;

internal static class PresetAdvisorTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("advisor: classifies score tiers at their boundaries", () =>
        {
            Assert.Equal(CpuTier.VeryLow, PresetAdvisor.Classify(0));
            Assert.Equal(CpuTier.VeryLow, PresetAdvisor.Classify(99.99));
            Assert.Equal(CpuTier.Low, PresetAdvisor.Classify(100));
            Assert.Equal(CpuTier.Low, PresetAdvisor.Classify(179.99));
            Assert.Equal(CpuTier.Entry, PresetAdvisor.Classify(180));
            Assert.Equal(CpuTier.Entry, PresetAdvisor.Classify(299.99));
            Assert.Equal(CpuTier.Mainstream, PresetAdvisor.Classify(300));
        });

        runner.Run("advisor: very weak machine keeps the RAM safety floor", () =>
        {
            PresetRecommendation recommendation = PresetAdvisor.Recommend(
                score: 10,
                logicalProcessors: 2,
                totalRamMegabytes: 1024);

            Assert.Equal(1, recommendation.CoreCount);
            Assert.Equal(60.0, recommendation.CpuPercent);
            Assert.Equal(512UL, recommendation.RamMegabytes);
            Assert.Equal(CpuTier.VeryLow, recommendation.Tier);
        });

        runner.Run("advisor: mainstream machine gets half the CPUs and the RAM cap", () =>
        {
            PresetRecommendation recommendation = PresetAdvisor.Recommend(
                score: 500,
                logicalProcessors: 32,
                totalRamMegabytes: 16384);

            Assert.Equal(16, recommendation.CoreCount);
            Assert.Equal(90.0, recommendation.CpuPercent);
            Assert.Equal(4096UL, recommendation.RamMegabytes);
            Assert.Equal(CpuTier.Mainstream, recommendation.Tier);
        });

        runner.Run("advisor: one logical CPU still yields a usable target", () =>
        {
            PresetRecommendation recommendation = PresetAdvisor.Recommend(
                score: 50,
                logicalProcessors: 1,
                totalRamMegabytes: 4096);

            Assert.Equal(1, recommendation.CoreCount);
            Assert.True(recommendation.Rationale.Count >= 4, "Rationale should explain the decision.");
        });

        runner.Run("advisor: rejects invalid input", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => PresetAdvisor.Recommend(100, 0, 4096));
            Assert.Throws<ArgumentOutOfRangeException>(() => PresetAdvisor.Recommend(-1, 4, 4096));
        });
    }
}
