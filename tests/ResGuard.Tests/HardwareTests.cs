using ResGuard.Core.Calibration;
using ResGuard.Core.Host;

namespace ResGuard.Tests;

internal static class HardwareTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("hardware: CPU topology is internally consistent", () =>
        {
            CpuTopology topology = CpuTopology.Detect();
            Assert.True(topology.PhysicalCores >= 1, "Physical cores must be positive.");
            Assert.True(topology.LogicalProcessors >= topology.PhysicalCores, "Logical CPUs must cover physical cores.");
            Assert.True(topology.ThreadsPerCore >= 1, "Threads per core must be positive.");
            Assert.True(topology.ProcessorGroups >= 1, "At least one processor group is expected.");
            Assert.True(topology.NumaNodes >= 1, "At least one NUMA node is expected.");
            Assert.True(topology.Packages >= 1, "At least one package is expected.");
            Assert.True(topology.L3CacheBytes > 0, "L3 cache should be reported.");
        });

        runner.Run("hardware: logical CPUs map to physical cores", () =>
        {
            CpuTopology topology = CpuTopology.Detect();
            IReadOnlyList<LogicalCpu> cpus = CpuTopology.EnumerateLogicalCpus();
            Assert.Equal(Math.Min(Environment.ProcessorCount, 64), cpus.Count);
            Assert.True(cpus.All(cpu => cpu.PhysicalCore >= 0), "Core indices must be non-negative.");
            Assert.True(
                cpus.GroupBy(cpu => cpu.PhysicalCore).All(group => group.Count() <= topology.ThreadsPerCore),
                "A physical core cannot have more threads than ThreadsPerCore.");
        });

        runner.Run("hardware: default selection uses distinct physical cores", () =>
        {
            IReadOnlyList<int> defaults = CpuTopology.DefaultCoreIndices(2);
            Assert.Equal(2, defaults.Count);
            Assert.Equal(2, defaults.Distinct().Count());

            IReadOnlyList<LogicalCpu> cpus = CpuTopology.EnumerateLogicalCpus();
            int distinctCores = defaults
                .Select(index => cpus.First(cpu => cpu.LogicalIndex == index).PhysicalCore)
                .Distinct()
                .Count();
            Assert.Equal(2, distinctCores);
        });

        runner.Run("hardware: one thread per core covers every physical core", () =>
        {
            Assert.Equal(CpuTopology.Detect().PhysicalCores, CpuTopology.OneThreadPerCore().Count);
        });

        runner.Run("hardware: CPUID identity is populated", () =>
        {
            CpuIdentity identity = CpuIdentity.Detect();
            Assert.True(identity.Vendor.Length > 0, "Vendor must not be empty.");
            Assert.True(identity.Family > 0, "Family must be populated on x64.");
        });

        runner.Run("hardware: memory status is coherent", () =>
        {
            MemoryStatus memory = MemoryStatus.Query();
            Assert.True(memory.TotalBytes > 0, "Total memory must be positive.");
            Assert.True(memory.AvailableBytes <= memory.TotalBytes, "Available memory cannot exceed total.");
            Assert.True(memory.LoadPercent <= 100, "Load is a percentage.");
            Assert.True(memory.TotalMegabytes >= 512, "A Windows machine has at least 512 MB.");
        });

        runner.Run("hardware: power profile resolves known schemes", () =>
        {
            Assert.Equal("Balanced", PowerProfile.NameFor(PowerProfile.BalancedGuid.ToLowerInvariant()));
            Assert.Equal("High performance", PowerProfile.NameFor(PowerProfile.HighPerformanceGuid));
            Assert.Equal("Power saver", PowerProfile.NameFor(PowerProfile.PowerSaverGuid));
            Assert.Equal("unknown", PowerProfile.NameFor(null));

            PowerProfile profile = PowerProfile.Detect();
            Assert.True(profile.SchemeName.Length > 0, "Scheme name must not be empty.");
        });

        runner.Run("hardware: PE architecture is detected", () =>
        {
            Assert.Equal(PeArchitecture.X64, PeInspector.Detect(Environment.ProcessPath!));
            Assert.Equal(
                PeArchitecture.Unknown,
                PeInspector.Detect(Path.Combine(Path.GetTempPath(), "resguard-missing.exe")));

            string text = Path.Combine(Path.GetTempPath(), $"resguard-pe-{Guid.NewGuid():N}.txt");
            File.WriteAllText(text, "not a PE file");
            try
            {
                Assert.Equal(PeArchitecture.Unknown, PeInspector.Detect(text));
            }
            finally
            {
                File.Delete(text);
            }
        });

        runner.Run("hardware: adapter classification and descriptions", () =>
        {
            Assert.Equal(GpuAdapterClass.Discrete, GpuAdapters.Classify("AMD Radeon RX 6700 XT"));
            Assert.Equal(GpuAdapterClass.Integrated, GpuAdapters.Classify("AMD Radeon(TM) Graphics"));
            Assert.Equal(GpuAdapterClass.Discrete, GpuAdapters.Classify("Intel Arc A770"));
            Assert.Equal(GpuAdapterClass.Unknown, GpuAdapters.Classify("Microsoft Basic Display"));
            Assert.Equal("x64", PeInspector.Describe(PeArchitecture.X64));
            Assert.Equal("unknown", PeInspector.Describe(PeArchitecture.Unknown));
            Assert.Equal("1234", PowerProfile.NameFor("1234"));
            Assert.Equal("x86 (32-bit)", PeInspector.Describe(PeArchitecture.X86));
            Assert.Equal("ARM64", PeInspector.Describe(PeArchitecture.Arm64));
        });

        runner.Run("hardware: GPU PCI ids are parsed", () =>
        {
            (uint VendorId, uint DeviceId) pci =
                GpuAdapters.ParsePciId(@"PCI\VEN_10DE&DEV_2860&SUBSYS_12345678")
                ?? throw new InvalidOperationException("Expected PCI IDs.");
            Assert.Equal((0x10DEu, 0x2860u), pci);

            (uint VendorId, uint DeviceId) lowercase =
                GpuAdapters.ParsePciId(@"pci\ven_10de&dev_2d18&subsys_8e35103c")
                ?? throw new InvalidOperationException("Expected lowercase PCI IDs.");
            Assert.Equal((0x10DEu, 0x2D18u), lowercase);

            Assert.True(GpuAdapters.ParsePciId("not a pci id") is null, "Invalid IDs must return null.");
            Assert.True(GpuAdapters.ParsePciId(null) is null, "Null must return null.");
        });

        runner.Run("hardware: GPU copy bandwidth is measured natively", () =>
        {
            if (GpuBenchmark.FindLibrary() is null)
            {
                Console.WriteLine("      (skipped: ResGuard.Bench.dll is not present)");
                return;
            }

            GpuBenchmarkResult? result = GpuBenchmark.TryMeasure();
            Assert.True(result is not null, "The native GPU benchmark should return a result on a D3D11 machine.");
            Assert.True(result!.CopyBandwidthGigabytesPerSecond > 0, "Bandwidth must be positive.");
            Assert.True(result.Elapsed > TimeSpan.Zero, "Elapsed time must be positive.");
            Console.WriteLine($"      GPU copy bandwidth: {result.CopyBandwidthGigabytesPerSecond:0.0} GB/s");
        });
    }
}
