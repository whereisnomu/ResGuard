namespace ResGuard.Core.Presets;

/// <summary>Root document of presets.json.</summary>
public sealed record PresetCatalog
{
    public int SchemaVersion { get; init; } = 1;

    public List<ResourcePreset> Presets { get; init; } = [];

    public ResourcePreset? Find(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Presets.FirstOrDefault(
            preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<ResourcePreset> MatchScore(double score)
    {
        return Presets
            .Where(preset =>
                (preset.MinCpuScore is null || score >= preset.MinCpuScore) &&
                (preset.MaxCpuScore is null || score <= preset.MaxCpuScore))
            .OrderBy(preset => preset.MinCpuScore ?? double.MinValue)
            .ToList();
    }
}
