namespace ResGuard.Core.Host;

/// <summary>Maps the GUI GPU-era selector to a search token.</summary>
public static class GpuEraFilter
{
    public static string Token(int index) => index switch
    {
        1 => "GeForce",
        2 => "Radeon",
        3 => "Intel",
        4 => "Vega",
        _ => string.Empty,
    };
}
