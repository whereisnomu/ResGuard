namespace ResGuard.Core.Presets;

/// <summary>Root document of presets.json (schema version 2).</summary>
public sealed record PresetCatalog
{
    public int SchemaVersion { get; init; } = 2;

    public CalibrationAnchor? Anchor { get; init; }

    public List<ResourcePreset> Presets { get; init; } = [];

    /// <summary>Named performance tiers (potato, low, medium, ...), schema 3+.</summary>
    public List<PerformancePreset> PerformancePresets { get; init; } = [];

    public PerformancePreset? FindPerformance(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return PerformancePresets.FirstOrDefault(
            preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Filters hardware presets by free text (CPU, GPU, description) and an inclusive year range.</summary>
    public IReadOnlyList<ResourcePreset> FilterPresets(string? search, int? minYear, int? maxYear)
    {
        IEnumerable<ResourcePreset> query = Presets;

        if (minYear is int minimum)
        {
            query = query.Where(preset => preset.Year is int year && year >= minimum);
        }

        if (maxYear is int maximum)
        {
            query = query.Where(preset => preset.Year is int year && year <= maximum);
        }

        string[] tokens = string.IsNullOrWhiteSpace(search)
            ? []
            : search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 0)
        {
            query = query.Where(preset => tokens.All(token =>
                Contains(preset.Name, token) ||
                Contains(preset.CpuMatch, token) ||
                Contains(preset.Gpu, token) ||
                Contains(preset.Description, token) ||
                Contains(preset.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture), token)));
        }

        return query
            .OrderBy(preset => preset.Year ?? int.MaxValue)
            .ThenBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Contains(string? value, string text) =>
        value is not null && value.Contains(text, StringComparison.OrdinalIgnoreCase);

    public ResourcePreset? Find(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Presets.FirstOrDefault(
            preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Best-effort hardware match against the installed CPU name.</summary>
    public ResourcePreset? FindByCpu(string? cpuName)
    {
        if (string.IsNullOrWhiteSpace(cpuName))
        {
            return null;
        }

        return Presets.FirstOrDefault(preset =>
            !string.IsNullOrWhiteSpace(preset.CpuMatch) &&
            cpuName.Contains(preset.CpuMatch, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Point estimate of the ResGuard score for a preset, if it can be derived.</summary>
    public double? EstimatedScore(ResourcePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (preset.ReferencePassmarkSingleThread is not double reference ||
            Anchor is not { PassmarkSingleThread: > 0 } anchor)
        {
            return null;
        }

        return anchor.ResGuardScore * reference / anchor.PassmarkSingleThread;
    }

    /// <summary>Score range for a preset: explicit measured range first, otherwise the anchor estimate ± uncertainty.</summary>
    public (double Min, double Max)? ScoreRange(ResourcePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        if (preset.MinCpuScore is double min && preset.MaxCpuScore is double max)
        {
            return (min, max);
        }

        if (EstimatedScore(preset) is not double estimate || Anchor is not { } anchor)
        {
            return null;
        }

        double uncertainty = Math.Clamp(anchor.UncertaintyFraction, 0, 0.5);
        return (estimate * (1 - uncertainty), estimate * (1 + uncertainty));
    }

    /// <summary>Presets whose range contains the score, closest estimate first.</summary>
    public IReadOnlyList<ResourcePreset> MatchScore(double score)
    {
        return Presets
            .Select(preset => (Preset: preset, Range: ScoreRange(preset)))
            .Where(item => item.Range is { } range && score >= range.Min && score <= range.Max)
            .OrderBy(item => Math.Abs(((item.Range!.Value.Min + item.Range.Value.Max) / 2) - score))
            .Select(item => item.Preset)
            .ToList();
    }
}
