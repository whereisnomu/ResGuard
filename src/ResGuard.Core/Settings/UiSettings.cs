using System.Text.Json;

namespace ResGuard.Core.Settings;

/// <summary>Window, theme and overlay preferences persisted between runs.</summary>
public sealed record UiSettings
{
    public int SchemaVersion { get; init; } = 1;

    public string Theme { get; init; } = "light";

    public double Width { get; init; } = 980;

    public double Height { get; init; } = 820;

    public double? Left { get; init; }

    public double? Top { get; init; }

    public int OverlayOpacity { get; init; } = 224;

    public int OverlayCorner { get; init; }
}

public static class UiSettingsStore
{
    public const int CurrentSchemaVersion = 1;
    private static readonly string[] Themes = ["light", "dark", "retro"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ResGuard",
        "ui.json");

    public static UiSettings Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return new UiSettings();
        }

        using FileStream stream = File.OpenRead(path);
        UiSettings settings = JsonSerializer.Deserialize<UiSettings>(stream, JsonOptions)
            ?? throw new InvalidDataException($"Settings file '{path}' is empty.");
        Validate(settings);
        return settings;
    }

    public static void Save(string path, UiSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate(settings);

        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = fullPath + ".tmp";
        using (FileStream stream = File.Create(tempPath))
        {
            JsonSerializer.Serialize(stream, settings, JsonOptions);
        }

        File.Move(tempPath, fullPath, overwrite: true);
    }

    public static void Validate(UiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported UI settings schema {settings.SchemaVersion}; expected {CurrentSchemaVersion}.");
        }

        if (!Themes.Contains(settings.Theme, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Unknown theme '{settings.Theme}'. Use light, dark or retro.");
        }

        if (!IsFiniteInRange(settings.Width, 400, 10_000) || !IsFiniteInRange(settings.Height, 300, 10_000))
        {
            throw new InvalidDataException("Window size is out of range.");
        }

        if ((settings.Left is double left && !IsFiniteInRange(left, -100_000, 100_000)) ||
            (settings.Top is double top && !IsFiniteInRange(top, -100_000, 100_000)))
        {
            throw new InvalidDataException("Window position is out of range.");
        }

        if (settings.OverlayOpacity is < 0 or > 255)
        {
            throw new InvalidDataException("Overlay opacity must be 0..255.");
        }

        if (settings.OverlayCorner is < 0 or > 3)
        {
            throw new InvalidDataException("Overlay corner must be 0..3.");
        }
    }

    private static bool IsFiniteInRange(double value, double minimum, double maximum) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value >= minimum && value <= maximum;
}
