using System.Globalization;
using ResGuard.Core.Calibration;
using ResGuard.Core.Validation;

namespace ResGuard.Core.Presets;

/// <summary>
/// Turns a CPU score and machine size into conservative limits. All numbers here are
/// policy, not measured hardware facts: they are clamped by <see cref="LimitPolicy"/>
/// so a preset can never configure a system-lockout value.
/// </summary>
public static class PresetAdvisor
{
    /// <summary>One logical processor is always left to Windows and the shell.</summary>
    public const int ReservedLogicalProcessors = 1;

    public const double LowThreshold = 100;
    public const double EntryThreshold = 180;
    public const double MainstreamThreshold = 300;

    public const ulong RamReserveMegabytes = 2048;

    public static CpuTier Classify(double score) => score switch
    {
        < LowThreshold => CpuTier.VeryLow,
        < EntryThreshold => CpuTier.Low,
        < MainstreamThreshold => CpuTier.Entry,
        _ => CpuTier.Mainstream,
    };

    public static PresetRecommendation Recommend(
        double score,
        int logicalProcessors,
        ulong totalRamMegabytes,
        string? presetName = null)
    {
        if (logicalProcessors < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalProcessors), logicalProcessors, "At least one logical processor is required.");
        }

        if (double.IsNaN(score) || score < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, "CPU score must be non-negative.");
        }

        CpuTier tier = Classify(score);

        int coreCount = Math.Max(
            1,
            Math.Min(
                logicalProcessors - ReservedLogicalProcessors,
                (int)Math.Ceiling(logicalProcessors / 2.0)));

        double cpuPercent = tier switch
        {
            CpuTier.VeryLow => 60,
            CpuTier.Low => 70,
            CpuTier.Entry => 80,
            _ => 90,
        };

        ulong tierRamCap = tier switch
        {
            CpuTier.VeryLow => 1024,
            CpuTier.Low => 2048,
            CpuTier.Entry => 3072,
            _ => 4096,
        };

        ulong availableRam = totalRamMegabytes > RamReserveMegabytes
            ? totalRamMegabytes - RamReserveMegabytes
            : 0;
        ulong ramMegabytes = Math.Min(
            tierRamCap,
            Math.Max(LimitPolicy.MinimumRamMegabytes, availableRam));

        var rationale = new List<string>
        {
            FormattableString.Invariant($"CPU score {score:0.##} -> tier {tier}."),
            FormattableString.Invariant(
                $"Target gets {coreCount} of {logicalProcessors} logical CPU(s); {ReservedLogicalProcessors} reserved for Windows."),
            FormattableString.Invariant($"CPU hard cap {cpuPercent:0.##}% of the selected cores."),
            FormattableString.Invariant(
                $"RAM limit {ramMegabytes} MB (tier cap {tierRamCap} MB, system {totalRamMegabytes} MB, reserve {RamReserveMegabytes} MB)."),
        };

        if (presetName is not null)
        {
            rationale.Add($"Derived from preset '{presetName}'.");
        }

        return new PresetRecommendation
        {
            Score = score,
            Tier = tier,
            CoreCount = coreCount,
            CpuPercent = cpuPercent,
            RamMegabytes = ramMegabytes,
            MatchedPreset = presetName,
            Rationale = rationale,
        };
    }
}
