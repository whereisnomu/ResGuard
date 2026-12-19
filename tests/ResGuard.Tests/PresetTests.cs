using ResGuard.Core.Presets;

namespace ResGuard.Tests;

internal static class PresetTests
{
    private static PresetCatalog SampleCatalog() => new()
    {
        Anchor = new CalibrationAnchor
        {
            Cpu = "Test CPU",
            ResGuardScore = 400,
            PassmarkSingleThread = 4000,
            UncertaintyFraction = 0.1,
        },
        Presets =
        [
            new ResourcePreset
            {
                Name = "weak",
                CpuMatch = "Celeron N4020",
                Cores = 2,
                Threads = 2,
                TypicalRamMegabytes = 4096,
                ReferencePassmarkSingleThread = 1000,
            },
            new ResourcePreset
            {
                Name = "measured",
                MinCpuScore = 300,
                MaxCpuScore = 500,
                DataQuality = PresetDataQuality.Measured,
            },
        ],
    };

    public static void Run(TestRunner runner)
    {
        runner.Run("presets: round-trip through JSON", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"resguard-presets-{Guid.NewGuid():N}.json");
            try
            {
                PresetStore.Save(path, SampleCatalog());
                PresetCatalog loaded = PresetStore.Load(path);
                ResourcePreset preset = loaded.Find("WEAK")
                    ?? throw new InvalidOperationException("Preset not found after reload.");

                Assert.Equal("Celeron N4020", preset.CpuMatch!);
                Assert.Equal(2, preset.Cores!.Value);
                Assert.Equal(PresetDataQuality.Estimated, preset.DataQuality);
                Assert.Equal(100.0, loaded.EstimatedScore(preset)!.Value);

                string json = File.ReadAllText(path);
                Assert.True(json.Contains("\"measured\"", StringComparison.Ordinal), "Enums should serialize as camel-case strings.");
            }
            finally
            {
                File.Delete(path);
            }
        });

        runner.Run("presets: explicit ranges override the anchor estimate", () =>
        {
            PresetCatalog catalog = SampleCatalog();
            ResourcePreset measured = catalog.Find("measured")!;
            Assert.Equal((300.0, 500.0), catalog.ScoreRange(measured)!.Value);
            Assert.Equal(1, catalog.MatchScore(400).Count);
            Assert.Equal("measured", catalog.MatchScore(400)[0].Name);
        });

        runner.Run("presets: anchor estimates carry the uncertainty band", () =>
        {
            PresetCatalog catalog = SampleCatalog();
            ResourcePreset weak = catalog.Find("weak")!;
            (double min, double max) = catalog.ScoreRange(weak)!.Value;
            Assert.True(Math.Abs(min - 90.0) < 1e-9, $"Expected 90, got {min}.");
            Assert.True(Math.Abs(max - 110.0) < 1e-9, $"Expected 110, got {max}.");
            Assert.Equal("weak", catalog.MatchScore(100)[0].Name);
        });

        runner.Run("presets: hardware names match by substring", () =>
        {
            PresetCatalog catalog = SampleCatalog();
            Assert.Equal("weak", catalog.FindByCpu("Intel Celeron N4020 @ 1.10GHz")!.Name);
            Assert.True(catalog.FindByCpu("Ryzen 9") is null, "Unknown CPU should not match.");
            Assert.True(catalog.FindByCpu(null) is null, "Null CPU name should not match.");
        });

        runner.Run("presets: rejects RAM below the safety floor", () =>
        {
            var preset = new ResourcePreset
            {
                Name = "bad-ram",
                TypicalRamMegabytes = 256,
                ReferencePassmarkSingleThread = 1000,
            };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(preset, SampleCatalog().Anchor));
        });

        runner.Run("presets: rejects a preset without a score source", () =>
        {
            var preset = new ResourcePreset { Name = "no-score" };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(preset, SampleCatalog().Anchor));
        });

        runner.Run("presets: rejects a reference value without an anchor", () =>
        {
            var preset = new ResourcePreset { Name = "orphan", ReferencePassmarkSingleThread = 1000 };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(preset, anchor: null));
        });

        runner.Run("presets: rejects an old schema version", () =>
        {
            var catalog = new PresetCatalog { SchemaVersion = 1 };
            Assert.Throws<InvalidDataException>(() => PresetStore.Validate(catalog));
        });

        runner.Run("presets: performance tiers respect the floors", () =>
        {
            Assert.Throws<InvalidDataException>(() => PresetStore.ValidatePerformance(
                new PerformancePreset { Name = "bad-cpu", Label = "Bad", CoreCount = 1, CpuPercent = 4, RamMegabytes = 512 }));
            Assert.Throws<InvalidDataException>(() => PresetStore.ValidatePerformance(
                new PerformancePreset { Name = "bad-ram", Label = "Bad", CoreCount = 1, CpuPercent = 50, RamMegabytes = 256 }));
            PresetStore.ValidatePerformance(
                new PerformancePreset { Name = "ok", Label = "Ok", CoreCount = 2, CpuPercent = 60, RamMegabytes = 1024 });
        });

        runner.Run("presets: import merge replaces entries by name", () =>
        {
            PresetCatalog existing = SampleCatalog();
            var imported = new PresetCatalog
            {
                SchemaVersion = 3,
                Presets =
                [
                    new ResourcePreset { Name = "weak", MinCpuScore = 100, MaxCpuScore = 200 },
                    new ResourcePreset { Name = "new-cpu", MinCpuScore = 10, MaxCpuScore = 20 },
                ],
                PerformancePresets =
                [
                    new PerformancePreset
                    {
                        Name = "potato",
                        Label = "Potato",
                        CoreCount = 1,
                        CpuPercent = 40,
                        RamMegabytes = 512,
                    },
                ],
            };

            PresetCatalog merged = PresetStore.Merge(existing, imported);
            Assert.Equal(3, merged.Presets.Count);
            Assert.Equal(200.0, merged.Find("weak")!.MaxCpuScore!.Value);
            Assert.True(merged.Find("new-cpu") is not null, "The new preset should be added.");
            Assert.True(merged.FindPerformance("potato") is not null, "The performance tier should be added.");
            Assert.True(merged.Anchor is not null, "The existing anchor should be preserved.");
        });

        runner.Run("presets: era and text filters", () =>
        {
            PresetCatalog catalog = PresetStore.Load("presets.json");
            IReadOnlyList<ResourcePreset> old = catalog.FilterPresets(null, null, 2010);
            Assert.True(old.Count >= 1, "There should be pre-2010 hardware.");
            Assert.True(old.All(preset => preset.Year <= 2010), "The year filter must hold.");

            IReadOnlyList<ResourcePreset> nvidia = catalog.FilterPresets("GTX", null, null);
            Assert.True(nvidia.Count >= 1, "The GTX preset should be searchable.");
            Assert.True(
                nvidia.Any(preset => preset.Gpu?.Contains("GTX", StringComparison.OrdinalIgnoreCase) == true),
                "Search must match GPU text.");

            Assert.True(
                catalog.FilterPresets("definitely-no-such-gpu", null, null).Count == 0,
                "An unknown search must return nothing.");

            IReadOnlyList<ResourcePreset> yearMatch = catalog.FilterPresets("2014", null, null);
            Assert.True(yearMatch.Count >= 1, "Searching a year should match presets.");
            Assert.True(yearMatch.All(preset => preset.Year == 2014), "Year search must match the year exactly.");

            IReadOnlyList<ResourcePreset> multiToken = catalog.FilterPresets("GTX 750", null, null);
            Assert.True(multiToken.Count >= 1, "Multi-token search should match GPU words.");
            Assert.True(
                multiToken.Any(preset => preset.Gpu?.Contains("GTX 750", StringComparison.OrdinalIgnoreCase) == true),
                "The GTX 750 Ti preset should match.");
        });

        runner.Run("presets: shipped database loads and covers 15 weak configurations", () =>
        {
            PresetCatalog catalog = PresetStore.Load("presets.json");
            Assert.True(catalog.Presets.Count >= 15, $"Expected at least 15 presets, got {catalog.Presets.Count}.");
            Assert.True(catalog.PerformancePresets.Count >= 6, $"Expected at least 6 performance tiers, got {catalog.PerformancePresets.Count}.");
            Assert.True(catalog.FindPerformance("potato") is not null, "The potato tier should exist.");
            Assert.True(catalog.Anchor is not null, "The shipped catalog must define an anchor.");
            Assert.True(
                catalog.Anchor!.Cpu.Contains("8945HX", StringComparison.OrdinalIgnoreCase),
                $"Unexpected anchor CPU '{catalog.Anchor.Cpu}'.");
            Assert.True(
                catalog.FindByCpu("Intel Celeron N4020 @ 1.10GHz") is not null,
                "A shipped preset should match a real weak CPU name.");
            foreach (ResourcePreset preset in catalog.Presets)
            {
                Assert.True(catalog.ScoreRange(preset) is not null, $"Preset '{preset.Name}' has no score range.");
            }
        });
    }
}
