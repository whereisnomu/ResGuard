namespace ResGuard.Core.Presets;

/// <summary>How much a preset's numbers can be trusted.</summary>
public enum PresetDataQuality
{
    /// <summary>Structural placeholder; not tied to real hardware.</summary>
    Template,

    /// <summary>Hardware facts are known, the performance range is extrapolated from a reference benchmark.</summary>
    Estimated,

    /// <summary>Performance range was measured with ResGuard on that hardware.</summary>
    Measured,
}
