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

        runner.Run("calibration: throttle factor matches the target share", () =>
        {
            Assert.Equal(25.0, ThrottleCalculator.ComputePercent(500, 125, 2));
            Assert.Equal(100.0, ThrottleCalculator.ComputePercent(500, 1000, 2));
            Assert.Equal(2.5, ThrottleCalculator.ComputePercent(500, 1, 2));
            Assert.Equal(1.0, ThrottleCalculator.ComputePercent(100, 1, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => ThrottleCalculator.ComputePercent(0, 100, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => ThrottleCalculator.ComputePercent(100, 100, 0));
        });
    }
}
