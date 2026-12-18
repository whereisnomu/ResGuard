using ResGuard.Core.Presets;

namespace ResGuard.Tests;

internal static class PresetTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("presets: round-trip through JSON", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"resguard-presets-{Guid.NewGuid():N}.json");
            try
            {
                var catalog = new PresetCatalog
                {
                    Presets =
                    [
                        new ResourcePreset
                        {
                            Name = "test",
                            Description = "round-trip",
                            MinCpuScore = 10,
                            MaxCpuScore = 20,
                            Cores = [0],
                            CpuPercent = 50,
                            RamMegabytes = 1024,
                        },
                    ],
                };

                PresetStore.Save(path, catalog, logicalProcessors: 4);
                PresetCatalog loaded = PresetStore.Load(path);
                ResourcePreset preset = loaded.Find("TEST")
                    ?? throw new InvalidOperationException("Preset not found after reload.");

                Assert.Equal("test", preset.Name);
                Assert.Equal(50.0, preset.CpuPercent!.Value);
                Assert.Equal(1024UL, preset.RamMegabytes!.Value);
                Assert.Equal(1, preset.Cores!.Count);
            }
            finally
            {
                File.Delete(path);
            }
        });

        runner.Run("presets: rejects RAM below the safety floor", () =>
        {
            var preset = new ResourcePreset { Name = "bad-ram", RamMegabytes = 256 };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(preset, 8));
        });

        runner.Run("presets: rejects CPU below the safety floor", () =>
        {
            var preset = new ResourcePreset { Name = "bad-cpu", Cores = [0], CpuPercent = 4 };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(preset, 8));
        });

        runner.Run("presets: score matching respects the range", () =>
        {
            var catalog = new PresetCatalog
            {
                Presets =
                [
                    new ResourcePreset { Name = "low", MinCpuScore = 0, MaxCpuScore = 50 },
                    new ResourcePreset { Name = "high", MinCpuScore = 50.1, MaxCpuScore = 200 },
                ],
            };

            Assert.Equal(1, catalog.MatchScore(25).Count);
            Assert.Equal("low", catalog.MatchScore(25)[0].Name);
            Assert.Equal("high", catalog.MatchScore(120)[0].Name);
        });
    }
}
