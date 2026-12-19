using ResGuard.Core.Graphics;
using ResGuard.Core.Jobs;
using ResGuard.Core.Profiles;

namespace ResGuard.Tests;

internal static class ProfileTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("priority: maps names to Win32 classes", () =>
        {
            Assert.Equal(JobPriority.BelowNormal, JobPriorityMap.Parse("below-normal"));
            Assert.Equal(JobPriority.High, JobPriorityMap.Parse("HIGH"));
            Assert.Equal(0x0000_4000u, JobPriorityMap.ToWin32(JobPriority.BelowNormal));
            Assert.Equal("above-normal", JobPriorityMap.ToCliValue(JobPriority.AboveNormal));
            Assert.Throws<ArgumentException>(() => JobPriorityMap.Parse("realtime"));
        });

        runner.Run("priority: selector indices round-trip", () =>
        {
            foreach (JobPriority priority in Enum.GetValues<JobPriority>())
            {
                Assert.Equal(priority, JobPriorityMap.FromIndex(JobPriorityMap.ToIndex(priority)));
            }

            Assert.Equal(JobPriority.Normal, JobPriorityMap.FromIndex(-1));
            Assert.Equal(JobPriority.Normal, JobPriorityMap.FromIndex(99));
            Assert.Equal(JobPriority.Normal, JobPriorityMap.FromIndex(int.MinValue));
        });

        runner.Run("priority: names round-trip for every value", () =>
        {
            foreach (JobPriority priority in Enum.GetValues<JobPriority>())
            {
                Assert.Equal(priority, JobPriorityMap.Parse(JobPriorityMap.ToCliValue(priority)));
            }
        });

        runner.Run("profiles: upsert and round-trip case-insensitively", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"resguard-profiles-{Guid.NewGuid():N}.json");
            string executable = Path.Combine(Path.GetTempPath(), "ResGuardProfileTest.EXE");
            try
            {
                var catalog = new ProfileCatalog();
                var profile = new AppProfile
                {
                    ExecutablePath = executable,
                    CoreCount = 2,
                    CpuPercent = 50,
                    RamMegabytes = 1024,
                    Priority = JobPriority.BelowNormal,
                    HookEnabled = true,
                    FpsLimit = 30,
                    GpuPreference = GpuPreference.Integrated,
                    OverlayEnabled = true,
                };

                catalog = ProfileStore.Upsert(catalog, profile);
                catalog = ProfileStore.Upsert(catalog, profile with { CpuPercent = 60 });
                Assert.Equal(1, catalog.Profiles.Count);

                ProfileStore.Save(path, catalog);
                ProfileCatalog loaded = ProfileStore.Load(path);
                AppProfile found = loaded.Find(executable.ToUpperInvariant())
                    ?? throw new InvalidOperationException("Profile was not found after reload.");

                Assert.Equal(60.0, found.CpuPercent!.Value);
                Assert.Equal(JobPriority.BelowNormal, found.Priority);
                Assert.Equal(GpuPreference.Integrated, found.GpuPreference);
                Assert.Equal(30u, found.FpsLimit);
            }
            finally
            {
                File.Delete(path);
            }
        });

        runner.Run("profiles: enforce safety floors and machine bounds", () =>
        {
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(
                new AppProfile { ExecutablePath = @"C:\x.exe", RamMegabytes = 256 }, 8));
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(
                new AppProfile { ExecutablePath = @"C:\x.exe", CoreCount = 1, CpuPercent = 4 }, 8));
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(
                new AppProfile { ExecutablePath = @"C:\x.exe", CoreCount = 99 }, 8));
        });

        runner.Run("profiles: exact core list is validated", () =>
        {
            var profile = new AppProfile { ExecutablePath = @"C:\x.exe", Cores = [0, 2], CoreCount = 2 };
            ProfileStore.Validate(profile, 4);
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(profile with { Cores = [0, 4] }, 4));
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(profile with { CoreCount = 3 }, 4));
            Assert.Throws<InvalidDataException>(() => ProfileStore.Validate(profile with { Cores = [1, 1], CoreCount = 2 }, 4));
        });

        runner.Run("profiles: import merge replaces entries by executable path", () =>
        {
            var existing = new ProfileCatalog
            {
                Profiles =
                [
                    new AppProfile { ExecutablePath = @"C:\a.exe", CpuPercent = 50 },
                    new AppProfile { ExecutablePath = @"C:\b.exe", CpuPercent = 60 },
                ],
            };
            var imported = new ProfileCatalog
            {
                Profiles = [new AppProfile { ExecutablePath = @"C:\A.EXE", CpuPercent = 90 }],
            };

            ProfileCatalog merged = ProfileStore.Merge(existing, imported);
            Assert.Equal(2, merged.Profiles.Count);
            Assert.Equal(90.0, merged.Find(@"C:\a.exe")!.CpuPercent!.Value);
            Assert.Equal(60.0, merged.Find(@"C:\b.exe")!.CpuPercent!.Value);
        });
    }
}
