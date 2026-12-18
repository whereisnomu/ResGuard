namespace ResGuard.Core.Calibration;

/// <summary>
/// Relative single-thread CPU score. Scores are comparable only between runs of the
/// same ResGuard build; they are not a passmark-style absolute benchmark.
/// </summary>
public sealed record CpuCalibrationResult(
    double Score,
    double IntegerOpsPerSecond,
    double FloatingPointOpsPerSecond,
    TimeSpan Elapsed,
    int LogicalProcessors,
    string Architecture)
{
    public double IntegerMops => IntegerOpsPerSecond / 1_000_000.0;

    public double FloatingPointMops => FloatingPointOpsPerSecond / 1_000_000.0;
}
