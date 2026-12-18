using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResGuard.Core.Watchdog;

public sealed record JournalRestoreResult(
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> Failures);

/// <summary>
/// Durable record written by the launcher before it applies settings. The watchdog reads
/// it after a crash and restores every captured registry value, then frees the job.
/// </summary>
public sealed record ResourceJournal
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

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public string? JobName { get; init; }

    public int? TargetProcessId { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public bool TerminateTargetOnRollback { get; init; } = true;

    public List<RegistryValueSnapshot> RegistryValues { get; init; } = [];

    public static ResourceJournal Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using FileStream stream = File.OpenRead(path);
        ResourceJournal journal = JsonSerializer.Deserialize<ResourceJournal>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Journal '{path}' is empty.");
        journal.Validate();
        return journal;
    }

    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate();

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Write-then-replace so the watchdog never reads a half-written journal.
        string tempPath = fullPath + ".tmp";
        using (FileStream stream = File.Create(tempPath))
        {
            JsonSerializer.Serialize(stream, this, JsonOptions);
        }

        File.Move(tempPath, fullPath, overwrite: true);
    }

    public JournalRestoreResult Restore()
    {
        var actions = new List<string>();
        var failures = new List<string>();
        foreach (RegistryValueSnapshot snapshot in RegistryValues)
        {
            try
            {
                actions.Add(snapshot.Restore());
            }
            catch (Exception ex) when (ex is
                UnauthorizedAccessException or
                IOException or
                InvalidOperationException or
                NotSupportedException or
                System.Security.SecurityException)
            {
                failures.Add($"{snapshot.Hive}\\{snapshot.KeyPath}\\{snapshot.ValueName}: {ex.Message}");
            }
        }

        return new JournalRestoreResult(actions, failures);
    }

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported journal schema version {SchemaVersion}; expected {CurrentSchemaVersion}.");
        }

        if (JobName is not null && string.IsNullOrWhiteSpace(JobName))
        {
            throw new InvalidDataException("Journal job name must not be empty.");
        }

        foreach (RegistryValueSnapshot snapshot in RegistryValues)
        {
            if (string.IsNullOrWhiteSpace(snapshot.KeyPath))
            {
                throw new InvalidDataException("Journal registry entry has an empty key path.");
            }

            if (snapshot.Existed && snapshot.Kind == Microsoft.Win32.RegistryValueKind.Unknown)
            {
                throw new InvalidDataException(
                    $"Journal registry entry '{snapshot.KeyPath}\\{snapshot.ValueName}' has no value kind.");
            }
        }
    }
}
