namespace ResGuard.Core.Calibration;

/// <summary>
/// Performance class derived from the relative ResGuard score. Thresholds are policy
/// constants of the preset advisor, not hardware facts.
/// </summary>
public enum CpuTier
{
    VeryLow,
    Low,
    Entry,
    Mainstream,
}
