using ResGuard.Core.Settings;

namespace ResGuard.Tests;

internal static class UiSettingsTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("ui settings: defaults when the file is missing", () =>
        {
            UiSettings settings = UiSettingsStore.Load(
                Path.Combine(Path.GetTempPath(), $"resguard-missing-{Guid.NewGuid():N}.json"));
            Assert.Equal("light", settings.Theme);
            Assert.Equal(980.0, settings.Width);
            Assert.Equal(224, settings.OverlayOpacity);
        });

        runner.Run("ui settings: round-trip", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"resguard-ui-{Guid.NewGuid():N}.json");
            try
            {
                var settings = new UiSettings
                {
                    Theme = "retro",
                    Width = 1200,
                    Height = 900,
                    Left = 10,
                    Top = 20,
                    OverlayOpacity = 180,
                    OverlayCorner = 3,
                };

                UiSettingsStore.Save(path, settings);
                UiSettings loaded = UiSettingsStore.Load(path);
                Assert.Equal("retro", loaded.Theme);
                Assert.Equal(1200.0, loaded.Width);
                Assert.Equal(20.0, loaded.Top!.Value);
                Assert.Equal(180, loaded.OverlayOpacity);
                Assert.Equal(3, loaded.OverlayCorner);
            }
            finally
            {
                File.Delete(path);
            }
        });

        runner.Run("ui settings: invalid values are rejected", () =>
        {
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { Theme = "neon" }));
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { Width = 10 }));
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { Height = double.NaN }));
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { OverlayOpacity = 300 }));
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { OverlayCorner = 4 }));
            Assert.Throws<InvalidDataException>(() => UiSettingsStore.Validate(new UiSettings { SchemaVersion = 99 }));
        });
    }
}
