using System.Text.Json;
using ResGuard.Core.Host;

namespace ResGuard.Cli;

/// <summary>Machine and hardware facts for agents and diagnostics.</summary>
internal static class HardwareCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static int Run(string[] args)
    {
        bool json = false;
        foreach (string argument in args)
        {
            switch (argument)
            {
                case "--json":
                    json = true;
                    break;
                case "-h" or "--help":
                    Console.WriteLine("Usage: resguard hardware [--json]");
                    return 0;
                default:
                    throw new ArgumentException($"Unknown hardware option '{argument}'.");
            }
        }

        CpuTopology topology = CpuTopology.Detect();
        CpuIdentity identity = CpuIdentity.Detect();
        MemoryStatus memory = MemoryStatus.Query();
        PowerProfile power = PowerProfile.Detect();
        IReadOnlyList<GpuAdapter> gpus = GpuAdapters.Enumerate();
        string? cpuName = SystemInfo.GetProcessorName();

        if (json)
        {
            var payload = new
            {
                cpu = cpuName,
                cpuid = new
                {
                    vendor = identity.Vendor,
                    family = identity.Family,
                    model = identity.Model,
                    stepping = identity.Stepping,
                },
                topology = new
                {
                    physicalCores = topology.PhysicalCores,
                    logicalProcessors = topology.LogicalProcessors,
                    smt = topology.SmtEnabled,
                    packages = topology.Packages,
                    processorGroups = topology.ProcessorGroups,
                    numaNodes = topology.NumaNodes,
                    l2CacheBytes = topology.L2CacheBytes,
                    l3CacheBytes = topology.L3CacheBytes,
                },
                memory = new
                {
                    totalMegabytes = memory.TotalMegabytes,
                    availableMegabytes = memory.AvailableMegabytes,
                    loadPercent = memory.LoadPercent,
                },
                power = new
                {
                    scheme = power.SchemeName,
                    schemeId = power.SchemeGuid,
                    hasBattery = power.HasBattery,
                    onAcPower = power.OnAcPower,
                },
                gpus = gpus.Select(gpu => new
                {
                    name = gpu.Name,
                    kind = gpu.Class.ToString(),
                    dedicatedVideoMemoryBytes = gpu.DedicatedVideoMemoryBytes,
                    vendorId = gpu.VendorId,
                    deviceId = gpu.DeviceId,
                    driverVersion = gpu.DriverVersion,
                }).ToList(),
            };

            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));
            return 0;
        }

        Console.WriteLine($"CPU           : {cpuName ?? "?"}");
        Console.WriteLine($"Cores/threads : {topology.PhysicalCores}/{topology.LogicalProcessors} (SMT {(topology.SmtEnabled ? "yes" : "no")})");
        Console.WriteLine($"Caches        : L2 {Megabytes(topology.L2CacheBytes)} MB, L3 {Megabytes(topology.L3CacheBytes)} MB");
        Console.WriteLine($"Topology      : {topology.Packages} package(s), {topology.ProcessorGroups} group(s), {topology.NumaNodes} NUMA node(s)");
        Console.WriteLine($"CPUID         : {identity.Vendor} family {identity.Family} model {identity.Model} step {identity.Stepping}");
        Console.WriteLine($"Memory        : {memory.TotalMegabytes} MB total, {memory.AvailableMegabytes} MB available, load {memory.LoadPercent}%");
        Console.WriteLine($"Power         : {power.SchemeName}, battery {power.HasBattery}, AC {power.OnAcPower}");
        Console.WriteLine($"GPUs          : {gpus.Count}");
        foreach (GpuAdapter gpu in gpus)
        {
            Console.WriteLine($"  - {gpu.Name} [{gpu.Class}, {gpu.MemoryLabel}, {gpu.HardwareLabel}]");
        }

        return 0;
    }

    private static ulong Megabytes(ulong bytes) => bytes / (1024 * 1024);
}
