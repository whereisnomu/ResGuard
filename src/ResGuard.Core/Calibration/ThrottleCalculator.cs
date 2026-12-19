using ResGuard.Core.Validation;

namespace ResGuard.Core.Calibration;

/// <summary>
/// Converts a measured host score and a target preset score into a CPU hard-cap
/// percentage of the selected cores, so the governed process has roughly the
/// target throughput. This is a resource-based approximation, not hardware
/// emulation.
/// </summary>
public static class ThrottleCalculator
{
    public static double ComputePercent(double hostScore, double targetScore, int selectedCores)
    {
        if (!(hostScore > 0) || double.IsNaN(hostScore) || double.IsInfinity(hostScore))
        {
            throw new ArgumentOutOfRangeException(nameof(hostScore), hostScore, "Host score must be finite and positive.");
        }

        if (targetScore < 0 || double.IsNaN(targetScore) || double.IsInfinity(targetScore))
        {
            throw new ArgumentOutOfRangeException(nameof(targetScore), targetScore, "Target score must be finite and non-negative.");
        }

        if (selectedCores < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(selectedCores), selectedCores, "At least one core is required.");
        }

        double minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(selectedCores);
        if (targetScore <= 0)
        {
            return minimum;
        }

        return Math.Clamp(targetScore / hostScore * 100.0, minimum, 100.0);
    }
}
