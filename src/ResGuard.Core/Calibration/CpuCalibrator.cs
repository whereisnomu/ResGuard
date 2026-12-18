using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Calibration;

/// <summary>
/// Short micro-benchmark used to match a machine to a preset. It measures
/// single-thread integer and floating-point throughput, then parallel integer
/// throughput to estimate how well the CPU scales across logical processors.
/// Scores are relative to this build, not absolute hardware ratings.
/// </summary>
public static class CpuCalibrator
{
    private const int IntegerIterations = 20_000_000;
    private const int FloatingIterations = 4_000_000;
    private const int Rounds = 3;
    private static long _sink;

    public static CpuCalibrationResult Run()
    {
        // Warm up JIT, caches and the thread pool before measuring.
        _sink = IntegerWork(IntegerIterations / 20);
        _sink ^= FloatingWork(FloatingIterations / 20);
        WarmUpParallel();

        double bestInteger = 0;
        double bestFloating = 0;
        var total = Stopwatch.StartNew();

        for (int round = 0; round < Rounds; round++)
        {
            var stopwatch = Stopwatch.StartNew();
            _sink = IntegerWork(IntegerIterations);
            stopwatch.Stop();
            bestInteger = Math.Max(bestInteger, IntegerIterations / stopwatch.Elapsed.TotalSeconds);

            stopwatch.Restart();
            _sink ^= FloatingWork(FloatingIterations);
            stopwatch.Stop();
            bestFloating = Math.Max(bestFloating, FloatingIterations / stopwatch.Elapsed.TotalSeconds);
        }

        double multiThread = MeasureMultiThreadInteger();
        total.Stop();

        double score = Math.Round(
            Math.Sqrt(bestInteger / 1_000_000.0 * (bestFloating / 1_000_000.0)),
            2);

        int processors = Math.Max(1, Environment.ProcessorCount);
        double scaling = multiThread / (bestInteger * processors);

        return new CpuCalibrationResult(
            score,
            bestInteger,
            bestFloating,
            multiThread,
            Math.Clamp(scaling, 0, 1),
            total.Elapsed,
            processors,
            RuntimeInformation.ProcessArchitecture.ToString());
    }

    private static long IntegerWork(int iterations)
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

        return accumulator;
    }

    private static long FloatingWork(int iterations)
    {
        double value = 1.0000001;
        double accumulator = 0;
        for (int i = 0; i < iterations; i++)
        {
            value = (value * 1.0000001) + 1e-9;
            accumulator += Math.Sqrt(value);
        }

        return BitConverter.DoubleToInt64Bits(accumulator);
    }

    private static void WarmUpParallel()
    {
        var checksums = new long[Environment.ProcessorCount];
        Parallel.For(0, checksums.Length, worker => checksums[worker] = IntegerWork(200_000));
        foreach (long checksum in checksums)
        {
            _sink ^= checksum;
        }
    }

    private static double MeasureMultiThreadInteger()
    {
        int workers = Math.Max(1, Environment.ProcessorCount);
        int iterationsPerWorker = IntegerIterations;
        var checksums = new long[workers];
        using var start = new ManualResetEventSlim(false);
        var threads = new Thread[workers];

        for (int worker = 0; worker < workers; worker++)
        {
            int index = worker;
            threads[worker] = new Thread(() =>
            {
                start.Wait();
                checksums[index] = IntegerWork(iterationsPerWorker);
            })
            {
                IsBackground = true,
                Name = $"resguard-calibrator-{worker}",
            };
            threads[worker].Start();
        }

        var stopwatch = Stopwatch.StartNew();
        start.Set();
        foreach (Thread thread in threads)
        {
            thread.Join();
        }

        stopwatch.Stop();

        long aggregate = 0;
        foreach (long checksum in checksums)
        {
            aggregate ^= checksum;
        }

        _sink ^= aggregate;
        return workers * (double)iterationsPerWorker / stopwatch.Elapsed.TotalSeconds;
    }
}
