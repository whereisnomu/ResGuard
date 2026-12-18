using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Calibration;

/// <summary>
/// Short single-thread micro-benchmark used to match a machine to a preset.
/// It measures integer (xorshift mix) and floating-point (sqrt) throughput,
/// takes the best of several rounds, and normalizes both to a relative score.
/// </summary>
public static class CpuCalibrator
{
    private const int IntegerIterations = 20_000_000;
    private const int FloatingIterations = 4_000_000;
    private const int Rounds = 3;
    private static long _sink;

    public static CpuCalibrationResult Run()
    {
        // Warm up JIT and caches before measuring.
        _ = IntegerKernel(IntegerIterations / 20);
        _ = FloatingKernel(FloatingIterations / 20);

        double bestInteger = 0;
        double bestFloating = 0;
        var total = Stopwatch.StartNew();

        for (int round = 0; round < Rounds; round++)
        {
            var stopwatch = Stopwatch.StartNew();
            long integerOps = IntegerKernel(IntegerIterations);
            stopwatch.Stop();
            bestInteger = Math.Max(bestInteger, integerOps / stopwatch.Elapsed.TotalSeconds);

            stopwatch.Restart();
            long floatingOps = FloatingKernel(FloatingIterations);
            stopwatch.Stop();
            bestFloating = Math.Max(bestFloating, floatingOps / stopwatch.Elapsed.TotalSeconds);
        }

        total.Stop();

        double score = Math.Round(
            Math.Sqrt(bestInteger / 1_000_000.0 * (bestFloating / 1_000_000.0)),
            2);

        return new CpuCalibrationResult(
            score,
            bestInteger,
            bestFloating,
            total.Elapsed,
            Environment.ProcessorCount,
            RuntimeInformation.ProcessArchitecture.ToString());
    }

    private static long IntegerKernel(int iterations)
    {
        long state = 88172645463325252L;
        long accumulator = 0;
        for (int i = 0; i < iterations; i++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            accumulator += state;
        }

        _sink = accumulator;
        return iterations;
    }

    private static long FloatingKernel(int iterations)
    {
        double value = 1.0000001;
        double accumulator = 0;
        for (int i = 0; i < iterations; i++)
        {
            value = (value * 1.0000001) + 1e-9;
            accumulator += Math.Sqrt(value);
        }

        _sink = BitConverter.DoubleToInt64Bits(accumulator);
        return iterations;
    }
}
