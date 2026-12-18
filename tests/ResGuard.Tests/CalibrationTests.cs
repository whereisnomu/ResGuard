using ResGuard.Core.Calibration;

namespace ResGuard.Tests;

internal static class CalibrationTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("calibration: produces a positive relative score", () =>
        {
            CpuCalibrationResult result = CpuCalibrator.Run();
            Assert.True(result.Score > 0, $"Expected a positive score, got {result.Score}.");
            Assert.True(result.IntegerMops > 0, "Integer throughput must be positive.");
            Assert.True(result.FloatingPointMops > 0, "Floating-point throughput must be positive.");
            Assert.True(result.MultiThreadIntegerMops > 0, "Parallel throughput must be positive.");
            Assert.True(result.ScalingEfficiency is >= 0 and <= 1, $"Scaling must be in [0,1], got {result.ScalingEfficiency}.");
            Assert.True(result.Elapsed > TimeSpan.Zero, "Elapsed time must be positive.");
            Assert.True(result.LogicalProcessors >= 1, "At least one logical processor is expected.");
        });
    }
}
