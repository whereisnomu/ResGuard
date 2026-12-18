namespace ResGuard.Core.Calibration;

/// <summary>
/// Relative CPU score. Scores are comparable only between runs of the same
/// ResGuard build; they are not a passmark-style absolute benchmark.
/// </summary>
public sealed record CpuCalibrationResult(
    double Score,
    double IntegerOpsPerSecond,
    double FloatingPointOpsPerSecond,
    double MultiThreadIntegerOpsPerSecond,
    double ScalingEfficiency,
    TimeSpan Elapsed,
    int LogicalProcessors,
    string Architecture)
{
    public double IntegerMops => IntegerOpsPerSecond / 1_000_000.0;

    public double FloatingPointMops => FloatingPointOpsPerSecond / 1_000_000.0;

    public double MultiThreadIntegerMops => MultiThreadIntegerOpsPerSecond / 1_000_000.0;
}
