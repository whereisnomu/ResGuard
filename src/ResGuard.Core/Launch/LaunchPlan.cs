using ResGuard.Core.Jobs;
using ResGuard.Core.Validation;

namespace ResGuard.Core.Launch;

/// <summary>Validated launch request with the native limits derived from it.</summary>
public sealed record LaunchPlan
{
    public required LaunchOptions Options { get; init; }

    public required JobLimits Limits { get; init; }

    public required int TotalLogicalProcessors { get; init; }

    public required int SelectedCoreCount { get; init; }

    public required bool AffinityRestricted { get; init; }

    public required bool CpuLimited { get; init; }

    public required uint CpuRateHundredths { get; init; }

    public required long JobMemoryLimitBytes { get; init; }

    public required long ProcessMemoryLimitBytes { get; init; }

    public required JobPriority? Priority { get; init; }

    public required JobIoLimits? IoRateControl { get; init; }

    public double EffectivePercentOfSystem => CpuRateHundredths / 100.0;

    public double EffectivePercentOfSelectedCores =>
        LimitPolicy.EffectivePercentOfSelectedCores(CpuRateHundredths, SelectedCoreCount, TotalLogicalProcessors);

    public static LaunchPlan Create(LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.JobName is not null && string.IsNullOrWhiteSpace(options.JobName))
        {
            throw new ArgumentException("Job name must not be empty.", nameof(options));
        }

        string executablePath = Path.GetFullPath(
            options.ExecutablePath,
            options.WorkingDirectory ?? Environment.CurrentDirectory);

        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException($"Target executable was not found: {executablePath}", executablePath);
        }

        if (options.WorkingDirectory is not null && !Directory.Exists(options.WorkingDirectory))
        {
            throw new DirectoryNotFoundException($"Working directory was not found: {options.WorkingDirectory}");
        }

        int totalLogicalProcessors = Environment.ProcessorCount;
        if (totalLogicalProcessors < 1)
        {
            throw new InvalidOperationException("No logical processors were reported.");
        }

        bool affinityRestricted = options.CoreIndices.Count > 0;
        int selectedCoreCount = totalLogicalProcessors;
        UIntPtr affinityMask = UIntPtr.Zero;

        if (affinityRestricted)
        {
            if (totalLogicalProcessors > 64)
            {
                throw new NotSupportedException(
                    $"This machine reports {totalLogicalProcessors} logical processors. Stage 1 supports core selection only within a single processor group (max 64).");
            }

            affinityMask = LimitPolicy.BuildAffinityMask(options.CoreIndices, totalLogicalProcessors);
            selectedCoreCount = options.CoreIndices.Distinct().Count();
        }

        uint cpuRate = ResolveCpuRate(options.CpuPercent, selectedCoreCount, totalLogicalProcessors);
        long jobMemoryLimitBytes = ResolveMemoryLimit(options.RamMegabytes);
        long processMemoryLimitBytes = ResolveMemoryLimit(options.ProcessMemoryMegabytes);
        JobIoLimits? ioRateControl = ResolveIoLimits(options.IoRateControl);

        var limits = new JobLimits
        {
            AffinityMask = affinityMask,
            CpuRateHundredths = cpuRate,
            JobMemoryLimitBytes = jobMemoryLimitBytes,
            ProcessMemoryLimitBytes = processMemoryLimitBytes,
            KillOnJobClose = options.KillOnJobClose,
            PriorityClass = options.Priority is JobPriority priority ? JobPriorityMap.ToWin32(priority) : 0,
            IoRateControl = ioRateControl,
        };

        return new LaunchPlan
        {
            Options = options with
            {
                ExecutablePath = executablePath,
                CoreIndices = affinityRestricted ? options.CoreIndices : Array.Empty<int>(),
            },
            Limits = limits,
            TotalLogicalProcessors = totalLogicalProcessors,
            SelectedCoreCount = selectedCoreCount,
            AffinityRestricted = affinityRestricted,
            CpuLimited = cpuRate > 0,
            CpuRateHundredths = cpuRate,
            JobMemoryLimitBytes = jobMemoryLimitBytes,
            ProcessMemoryLimitBytes = processMemoryLimitBytes,
            Priority = options.Priority,
            IoRateControl = ioRateControl,
        };
    }

    private static JobIoLimits? ResolveIoLimits(JobIoLimits? limits)
    {
        if (limits is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(limits.VolumeName) ||
            !string.Equals(
                Path.GetPathRoot(limits.VolumeName),
                limits.VolumeName,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "I/O rate control needs a volume root such as 'C:\\'.",
                nameof(limits));
        }

        if (limits.MaxIops < 0 || limits.MaxBandwidthBytesPerSecond < 0 || limits.ReservationIops < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limits), "I/O limits must be non-negative.");
        }

        if (limits.MaxIops == 0 && limits.MaxBandwidthBytesPerSecond == 0)
        {
            throw new ArgumentException("At least one I/O limit must be positive.", nameof(limits));
        }

        return limits;
    }

    private static uint ResolveCpuRate(double? cpuPercent, int selectedCoreCount, int totalLogicalProcessors)
    {
        if (cpuPercent is not double percent)
        {
            return 0;
        }

        if (double.IsNaN(percent) || percent <= 0 || percent > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cpuPercent),
                percent,
                "CPU percent must be in (0, 100].");
        }

        double logicalCpuBudget = percent / 100.0 * selectedCoreCount;
        if (logicalCpuBudget < LimitPolicy.MinimumCpuShareOfOneCore)
        {
            double minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(selectedCoreCount);
            throw new ArgumentOutOfRangeException(
                nameof(cpuPercent),
                percent,
                $"CPU limit would be below 5% of one logical core. Minimum for {selectedCoreCount} selected core(s) is {minimum:0.###}%.");
        }

        return LimitPolicy.ToWindowsCpuRate(percent, selectedCoreCount, totalLogicalProcessors);
    }

    private static long ResolveMemoryLimit(ulong? megabytes)
    {
        if (megabytes is not ulong value)
        {
            return 0;
        }

        if (value < LimitPolicy.MinimumRamMegabytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(megabytes),
                value,
                $"Memory limit must be at least {LimitPolicy.MinimumRamMegabytes} MB to keep the Windows shell responsive.");
        }

        ulong bytes = LimitPolicy.RamMegabytesToBytes(value);
        if (bytes > long.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(megabytes), value, "Memory limit is too large.");
        }

        return (long)bytes;
    }
}
