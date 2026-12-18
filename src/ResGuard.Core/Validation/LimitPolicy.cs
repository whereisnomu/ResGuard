namespace ResGuard.Core.Validation;

/// <summary>
/// Safety floors and unit conversions shared by the CLI, presets and the future UI.
/// Windows CPU rate control is expressed in hundredths of a percent of total system CPU,
/// while users configure a percentage of the cores selected for the job.
/// </summary>
public static class LimitPolicy
{
    public const ulong MinimumRamMegabytes = 512;
    public const double MinimumCpuShareOfOneCore = 0.05;
    public const uint MinimumCpuRateHundredths = 1;
    public const uint MaximumCpuRateHundredths = 10_000;

    /// <summary>Smallest allowed CPU percentage when the budget is relative to the selected cores.</summary>
    public static double MinimumCpuPercentOfSelectedCores(int selectedCoreCount)
    {
        if (selectedCoreCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(selectedCoreCount), selectedCoreCount, "At least one core must be selected.");
        }

        return MinimumCpuShareOfOneCore * 100.0 / selectedCoreCount;
    }

    public static ulong RamMegabytesToBytes(ulong megabytes) => checked(megabytes * 1024UL * 1024UL);

    /// <summary>
    /// Converts "percent of selected cores" to the Windows job CPU rate.
    /// The result is rounded up so the configured budget is never silently reduced.
    /// </summary>
    public static uint ToWindowsCpuRate(double percentOfSelectedCores, int selectedCoreCount, int totalLogicalProcessors)
    {
        if (selectedCoreCount <= 0 || selectedCoreCount > totalLogicalProcessors)
        {
            throw new ArgumentOutOfRangeException(nameof(selectedCoreCount), selectedCoreCount, "Selected core count must be in 1..totalLogicalProcessors.");
        }

        if (!(percentOfSelectedCores > 0) || percentOfSelectedCores > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(percentOfSelectedCores), percentOfSelectedCores, "CPU percent must be in (0, 100].");
        }

        double systemShare = percentOfSelectedCores / 100.0 * selectedCoreCount / totalLogicalProcessors;
        double hundredths = systemShare * MaximumCpuRateHundredths;

        if (hundredths >= MaximumCpuRateHundredths)
        {
            return MaximumCpuRateHundredths;
        }

        return Math.Max((uint)Math.Ceiling(hundredths), MinimumCpuRateHundredths);
    }

    /// <summary>Effective CPU percentage of the selected cores after Windows rate quantization.</summary>
    public static double EffectivePercentOfSelectedCores(uint rateHundredths, int selectedCoreCount, int totalLogicalProcessors)
    {
        if (selectedCoreCount <= 0 || totalLogicalProcessors <= 0)
        {
            return 0;
        }

        double systemShare = rateHundredths / (double)MaximumCpuRateHundredths;
        return systemShare * totalLogicalProcessors / selectedCoreCount * 100.0;
    }

    /// <summary>Builds a 64-bit affinity mask. Stage 1 supports a single processor group (max 64 CPUs).</summary>
    public static UIntPtr BuildAffinityMask(IEnumerable<int> coreIndices, int totalLogicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(coreIndices);

        if (totalLogicalProcessors is < 1 or > 64)
        {
            throw new NotSupportedException(
                $"Affinity selection requires 1..64 logical processors; this machine reports {totalLogicalProcessors}.");
        }

        ulong mask = 0;
        foreach (int index in coreIndices)
        {
            if (index < 0 || index >= totalLogicalProcessors)
            {
                throw new ArgumentOutOfRangeException(nameof(coreIndices), index, $"Core index must be in 0..{totalLogicalProcessors - 1}.");
            }

            ulong bit = 1UL << index;
            if ((mask & bit) != 0)
            {
                throw new ArgumentException($"Duplicate core index {index}.", nameof(coreIndices));
            }

            mask |= bit;
        }

        if (mask == 0)
        {
            throw new ArgumentException("At least one core must be selected.", nameof(coreIndices));
        }

        if (UIntPtr.Size == 4 && mask > uint.MaxValue)
        {
            throw new NotSupportedException("The affinity mask does not fit the 32-bit process address space.");
        }

        return new UIntPtr(mask);
    }
}
