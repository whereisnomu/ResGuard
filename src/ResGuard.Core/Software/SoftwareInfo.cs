namespace ResGuard.Core.Software;

/// <summary>Metadata read from the executable's version resource plus a heuristic category.</summary>
public sealed record SoftwareInfo
{
    public required string ExecutablePath { get; init; }

    public required string ProcessName { get; init; }

    public string? ProductName { get; init; }

    public string? FileDescription { get; init; }

    public string? CompanyName { get; init; }

    public string? FileVersion { get; init; }

    public required SoftwareCategory Category { get; init; }

    public bool AntiCheatDetected { get; init; }

    public string DisplayName => ProductName ?? FileDescription ?? ProcessName;

    public string Summary
    {
        get
        {
            string publisher = CompanyName is null ? "?" : CompanyName;
            string version = FileVersion is null ? string.Empty : $" {FileVersion}";
            string antiCheat = AntiCheatDetected ? ", anti-cheat" : string.Empty;
            return $"{DisplayName} ({publisher}{version}) [{Category}{antiCheat}]";
        }
    }
}
