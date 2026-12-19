using ResGuard.Core.Software;

namespace ResGuard.Tests;

internal static class SoftwareTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("software: known process names map to categories", () =>
        {
            Assert.Equal(SoftwareCategory.Office, SoftwareDetector.Categorize("EXCEL", null, null, null, false));
            Assert.Equal(SoftwareCategory.Browser, SoftwareDetector.Categorize("chrome", null, null, null, false));
            Assert.Equal(SoftwareCategory.Development, SoftwareDetector.Categorize("devenv", null, null, null, false));
            Assert.Equal(SoftwareCategory.Media, SoftwareDetector.Categorize("vlc", null, null, null, false));
            Assert.Equal(SoftwareCategory.Communication, SoftwareDetector.Categorize("discord", null, null, null, false));
            Assert.Equal(SoftwareCategory.System, SoftwareDetector.Categorize("csrss", null, null, null, false));
            Assert.Equal(SoftwareCategory.Utility, SoftwareDetector.Categorize("notepad", null, null, null, false));
            Assert.Equal(SoftwareCategory.Unknown, SoftwareDetector.Categorize("totally-unknown", null, null, null, false));
        });

        runner.Run("software: anti-cheat forces the game category", () =>
        {
            Assert.Equal(SoftwareCategory.Game, SoftwareDetector.Categorize("anything", null, null, null, true));
        });

        runner.Run("software: FL Studio is a media application", () =>
        {
            Assert.Equal(SoftwareCategory.Media, SoftwareDetector.Categorize("FL64", null, null, null, false));
            Assert.Equal(SoftwareCategory.Media, SoftwareDetector.Categorize("app", "FL Studio", "Image-Line", null, false));
        });

        runner.Run("software: metadata heuristics fill gaps", () =>
        {
            Assert.Equal(
                SoftwareCategory.Browser,
                SoftwareDetector.Categorize("app", "Mozilla Firefox", "Mozilla", null, false));
            Assert.Equal(
                SoftwareCategory.Development,
                SoftwareDetector.Categorize("app", "IntelliJ IDEA", "JetBrains", null, false));
        });

        runner.Run("software: detects a real executable", () =>
        {
            string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            SoftwareInfo info = SoftwareDetector.Detect(notepad);
            Assert.Equal("notepad", info.ProcessName);
            Assert.Equal(SoftwareCategory.Utility, info.Category);
            Assert.True(
                info.ExecutablePath.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase),
                "The detected path should be absolute.");
            Assert.True(info.Summary.Length > 0, "Summary must not be empty.");
        });

        runner.Run("software: category defaults respect the safety floors", () =>
        {
            foreach (SoftwareCategory category in Enum.GetValues<SoftwareCategory>())
            {
                CategoryDefaults defaults = CategoryDefaults.For(category);
                if (defaults.RamMegabytes is ulong ram)
                {
                    Assert.True(ram >= 512, $"{category}: RAM is below the 512 MB floor.");
                }

                if (defaults.CpuPercent is double cpu)
                {
                    int cores = defaults.CoreCount ?? Environment.ProcessorCount;
                    Assert.True(cpu / 100.0 * cores >= 0.05, $"{category}: CPU is below 5% of one core.");
                }
            }
        });
    }
}
