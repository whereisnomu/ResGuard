namespace ResGuard.Core.Jobs;

/// <summary>Job-wide priority class applied through JOB_OBJECT_LIMIT_PRIORITY_CLASS.</summary>
public enum JobPriority
{
    Idle,
    BelowNormal,
    Normal,
    AboveNormal,
    High,
}

public static class JobPriorityMap
{
    public static uint ToWin32(JobPriority priority) => priority switch
    {
        JobPriority.Idle => 0x0000_0040,
        JobPriority.BelowNormal => 0x0000_4000,
        JobPriority.Normal => 0x0000_0020,
        JobPriority.AboveNormal => 0x0000_8000,
        JobPriority.High => 0x0000_0080,
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown job priority."),
    };

    public static JobPriority Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return text.ToUpperInvariant() switch
        {
            "IDLE" => JobPriority.Idle,
            "BELOW-NORMAL" or "BELOW_NORMAL" or "BELOW" or "BELOWNORMAL" => JobPriority.BelowNormal,
            "NORMAL" => JobPriority.Normal,
            "ABOVE-NORMAL" or "ABOVE_NORMAL" or "ABOVE" or "ABOVENORMAL" => JobPriority.AboveNormal,
            "HIGH" => JobPriority.High,
            _ => throw new ArgumentException(
                $"Unknown priority '{text}'. Use idle, below-normal, normal, above-normal or high.",
                nameof(text)),
        };
    }

    public static string ToCliValue(JobPriority priority) => priority switch
    {
        JobPriority.Idle => "idle",
        JobPriority.BelowNormal => "below-normal",
        JobPriority.Normal => "normal",
        JobPriority.AboveNormal => "above-normal",
        JobPriority.High => "high",
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown job priority."),
    };

    /// <summary>Maps a GUI selector index to a priority; unknown indices fall back to Normal.</summary>
    public static JobPriority FromIndex(int index) => index switch
    {
        0 => JobPriority.Idle,
        1 => JobPriority.BelowNormal,
        2 => JobPriority.Normal,
        3 => JobPriority.AboveNormal,
        4 => JobPriority.High,
        _ => JobPriority.Normal,
    };

    /// <summary>Maps a priority to its GUI selector index.</summary>
    public static int ToIndex(JobPriority priority) => priority switch
    {
        JobPriority.Idle => 0,
        JobPriority.BelowNormal => 1,
        JobPriority.Normal => 2,
        JobPriority.AboveNormal => 3,
        JobPriority.High => 4,
        _ => 2,
    };
}
