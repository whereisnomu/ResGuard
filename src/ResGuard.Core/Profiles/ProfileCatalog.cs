namespace ResGuard.Core.Profiles;

/// <summary>Root document of profiles.json (schema version 1).</summary>
public sealed record ProfileCatalog
{
    public int SchemaVersion { get; init; } = 1;

    public List<AppProfile> Profiles { get; init; } = [];

    public AppProfile? Find(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string normalized = ProfileStore.Normalize(executablePath);
        return Profiles.FirstOrDefault(
            profile => ProfileStore.PathEquals(profile.ExecutablePath, normalized));
    }
}
