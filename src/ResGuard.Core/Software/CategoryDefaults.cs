using ResGuard.Core.Jobs;

namespace ResGuard.Core.Software;

/// <summary>
/// Conservative starting limits for a software category. Values are policy, and the
/// GUI still runs them through the normal Job Object validation (5%/one core, 512 MB).
/// </summary>
public sealed record CategoryDefaults
{
    public required SoftwareCategory Category { get; init; }

    /// <summary>Number of logical CPUs to give the target. Null means all.</summary>
    public int? CoreCount { get; init; }

    public double? CpuPercent { get; init; }

    public ulong? RamMegabytes { get; init; }

    public JobPriority Priority { get; init; } = JobPriority.Normal;

    public bool KillOnJobClose { get; init; }

    public bool HookEnabled { get; init; }

    public uint FpsLimit { get; init; } = 60;

    public bool OverlayEnabled { get; init; }

    /// <summary>False for system/unknown targets, where automatic limits would be unsafe.</summary>
    public bool LimitByDefault { get; init; } = true;

    public static CategoryDefaults For(SoftwareCategory category) => category switch
    {
        SoftwareCategory.Office => new CategoryDefaults
        {
            Category = category,
            CoreCount = 2,
            CpuPercent = 70,
            RamMegabytes = 2048,
            Priority = JobPriority.BelowNormal,
        },
        SoftwareCategory.Browser => new CategoryDefaults
        {
            Category = category,
            CoreCount = 2,
            CpuPercent = 80,
            RamMegabytes = 4096,
        },
        SoftwareCategory.Development => new CategoryDefaults
        {
            Category = category,
            CoreCount = 4,
            CpuPercent = 80,
            RamMegabytes = 4096,
            Priority = JobPriority.BelowNormal,
        },
        SoftwareCategory.Game => new CategoryDefaults
        {
            Category = category,
            CoreCount = 2,
            CpuPercent = 90,
            RamMegabytes = 4096,
            KillOnJobClose = true,
            HookEnabled = true,
            FpsLimit = 60,
        },
        SoftwareCategory.Media => new CategoryDefaults
        {
            Category = category,
            CoreCount = 2,
            CpuPercent = 80,
            RamMegabytes = 4096,
        },
        SoftwareCategory.Communication => new CategoryDefaults
        {
            Category = category,
            CoreCount = 2,
            CpuPercent = 60,
            RamMegabytes = 2048,
            Priority = JobPriority.BelowNormal,
        },
        SoftwareCategory.Utility => new CategoryDefaults
        {
            Category = category,
            CoreCount = 1,
            CpuPercent = 80,
            RamMegabytes = 2048,
        },
        SoftwareCategory.System => new CategoryDefaults
        {
            Category = category,
            LimitByDefault = false,
        },
        _ => new CategoryDefaults
        {
            Category = category,
            LimitByDefault = false,
        },
    };
}
