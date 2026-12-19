using System.Text.Json;
using System.Text.Json.Serialization;
using ResGuard.Core.Validation;

namespace ResGuard.Core.Profiles;

/// <summary>Durable, validated store for per-application profiles.</summary>
public static class ProfileStore
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ResGuard",
        "profiles.json");

    public static ProfileCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return new ProfileCatalog();
        }

        using FileStream stream = File.OpenRead(path);
        ProfileCatalog catalog = JsonSerializer.Deserialize<ProfileCatalog>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Profile file '{path}' contains no catalog.");
        Validate(catalog, Environment.ProcessorCount);
        return catalog;
    }

    public static void Save(string path, ProfileCatalog catalog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate(catalog, Environment.ProcessorCount);

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = fullPath + ".tmp";
        using (FileStream stream = File.Create(tempPath))
        {
            JsonSerializer.Serialize(stream, catalog, JsonOptions);
        }

        File.Move(tempPath, fullPath, overwrite: true);
    }

    public static ProfileCatalog Upsert(ProfileCatalog catalog, AppProfile profile)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(profile);
        Validate(profile, Environment.ProcessorCount);

        AppProfile normalized = profile with
        {
            ExecutablePath = Normalize(profile.ExecutablePath),
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        List<AppProfile> profiles = catalog.Profiles
            .Where(existing => !PathEquals(existing.ExecutablePath, normalized.ExecutablePath))
            .Append(normalized)
            .OrderBy(existing => existing.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return catalog with { Profiles = profiles };
    }

    /// <summary>Merges an imported profile catalog; imported entries win by executable path.</summary>
    public static ProfileCatalog Merge(ProfileCatalog existing, ProfileCatalog imported)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(imported);
        int processors = Environment.ProcessorCount;
        Validate(existing, processors);
        Validate(imported, processors);

        var byPath = new Dictionary<string, AppProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (AppProfile profile in existing.Profiles)
        {
            byPath[Normalize(profile.ExecutablePath)] = profile;
        }

        foreach (AppProfile profile in imported.Profiles)
        {
            byPath[Normalize(profile.ExecutablePath)] = profile;
        }

        return existing with
        {
            Profiles = byPath.Values
                .OrderBy(profile => profile.ExecutablePath, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
    }

    public static void Validate(ProfileCatalog catalog, int logicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentOutOfRangeException.ThrowIfLessThan(logicalProcessors, 1);

        if (catalog.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported profile schema version {catalog.SchemaVersion}; expected {CurrentSchemaVersion}.");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AppProfile profile in catalog.Profiles)
        {
            Validate(profile, logicalProcessors);
            if (!paths.Add(Normalize(profile.ExecutablePath)))
            {
                throw new InvalidDataException($"Duplicate profile for '{profile.ExecutablePath}'.");
            }
        }
    }

    public static void Validate(AppProfile profile, int logicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentOutOfRangeException.ThrowIfLessThan(logicalProcessors, 1);

        if (string.IsNullOrWhiteSpace(profile.ExecutablePath))
        {
            throw new InvalidDataException("Profile executable path must not be empty.");
        }

        int selectedCores;
        if (profile.Cores is { Count: > 0 } cores)
        {
            foreach (int core in cores)
            {
                if (core < 0 || core >= logicalProcessors)
                {
                    throw new InvalidDataException(
                        $"Profile '{profile.ExecutablePath}': core index {core} is outside 0..{logicalProcessors - 1}.");
                }
            }

            if (cores.Distinct().Count() != cores.Count)
            {
                throw new InvalidDataException(
                    $"Profile '{profile.ExecutablePath}': duplicate core indices.");
            }

            if (profile.CoreCount is int count && count != cores.Count)
            {
                throw new InvalidDataException(
                    $"Profile '{profile.ExecutablePath}': CoreCount does not match Cores.");
            }

            selectedCores = cores.Count;
        }
        else
        {
            selectedCores = profile.CoreCount ?? logicalProcessors;
        }

        if (selectedCores < 1 || selectedCores > logicalProcessors)
        {
            throw new InvalidDataException(
                $"Profile '{profile.ExecutablePath}': core count must be in 1..{logicalProcessors}.");
        }

        if (profile.CpuPercent is double cpuPercent)
        {
            if (double.IsNaN(cpuPercent) || cpuPercent <= 0 || cpuPercent > 100)
            {
                throw new InvalidDataException(
                    $"Profile '{profile.ExecutablePath}': CPU percent must be in (0, 100].");
            }

            if (cpuPercent / 100.0 * selectedCores < LimitPolicy.MinimumCpuShareOfOneCore)
            {
                double minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(selectedCores);
                throw new InvalidDataException(
                    $"Profile '{profile.ExecutablePath}': CPU limit is below 5% of one logical core; minimum is {minimum:0.###}%.");
            }
        }

        if (profile.RamMegabytes is ulong ram && ram < LimitPolicy.MinimumRamMegabytes)
        {
            throw new InvalidDataException(
                $"Profile '{profile.ExecutablePath}': RAM limit must be at least {LimitPolicy.MinimumRamMegabytes} MB.");
        }

        if (profile.FpsLimit > 1000)
        {
            throw new InvalidDataException(
                $"Profile '{profile.ExecutablePath}': FPS limit must be 0..1000.");
        }
    }

    public static string Normalize(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        return Path.GetFullPath(executablePath);
    }

    public static bool PathEquals(string left, string right)
    {
        return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
    }
}
