using ResGuard.Core.Host;
using ResGuard.Core.Launch;

namespace ResGuard.Tests;

internal static class CoreSelectionTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("core filter: parses ranges and lists", () =>
        {
            Assert.Equal("0,1,2,3,8,10", string.Join(',', CoreSelection.Parse("0-3,8,10", 32)));
            Assert.Equal("0,1", string.Join(',', CoreSelection.Parse("0,0,1", 32)));
            Assert.Equal("31", string.Join(',', CoreSelection.Parse("31", 32)));
        });

        runner.Run("core filter: rejects invalid input", () =>
        {
            Assert.Throws<ArgumentException>(() => CoreSelection.Parse("", 32));
            Assert.Throws<ArgumentException>(() => CoreSelection.Parse("5-3", 32));
            Assert.Throws<ArgumentOutOfRangeException>(() => CoreSelection.Parse("32", 32));
            Assert.Throws<ArgumentOutOfRangeException>(() => CoreSelection.Parse("-1", 32));
            Assert.Throws<ArgumentException>(() => CoreSelection.Parse("abc", 32));
        });

        runner.Run("process search: matches tokens against name and title", () =>
        {
            Assert.True(ProcessSearch.Matches("FL64", "FL Studio 2026", "FL 2026"), "Title tokens should match.");
            Assert.True(ProcessSearch.Matches("chrome", null, "CHROME"), "Names are case-insensitive.");
            Assert.True(ProcessSearch.Matches("chrome", null, ""), "An empty filter matches everything.");
            Assert.True(ProcessSearch.Matches("chrome", null, null), "A null filter matches everything.");
            Assert.True(!ProcessSearch.Matches("chrome", null, "firefox"), "Unknown tokens must not match.");
            Assert.True(!ProcessSearch.Matches("FL64", "FL Studio 2026", "FL 2025"), "All tokens must match.");
        });

        runner.Run("GPU era filter: maps selector indices to tokens", () =>
        {
            Assert.Equal("GeForce", GpuEraFilter.Token(1));
            Assert.Equal("Radeon", GpuEraFilter.Token(2));
            Assert.Equal("Intel", GpuEraFilter.Token(3));
            Assert.Equal("Vega", GpuEraFilter.Token(4));
            Assert.Equal(string.Empty, GpuEraFilter.Token(0));
            Assert.Equal(string.Empty, GpuEraFilter.Token(99));
            Assert.Equal(string.Empty, GpuEraFilter.Token(-1));
        });

        runner.Run("hardware era: maps selector indices to year ranges", () =>
        {
            Assert.Equal(((int?)null, (int?)null), HardwareEra.Range(0));
            Assert.Equal(((int?)null, (int?)2009), HardwareEra.Range(1));
            Assert.Equal(((int?)2010, (int?)2014), HardwareEra.Range(2));
            Assert.Equal(((int?)2015, (int?)2019), HardwareEra.Range(3));
            Assert.Equal(((int?)2020, (int?)null), HardwareEra.Range(4));
            Assert.Equal(((int?)null, (int?)null), HardwareEra.Range(99));
        });
    }
}
