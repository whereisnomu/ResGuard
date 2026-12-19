using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Host;

/// <summary>One logical processor with its physical core and Windows efficiency class.</summary>
public sealed record LogicalCpu(int LogicalIndex, int PhysicalCore, byte EfficiencyClass);

/// <summary>
/// Processor topology from GetLogicalProcessorInformation plus processor groups.
/// Stage 1-4 affinity remains limited to one processor group.
/// </summary>
public sealed record CpuTopology(
    int PhysicalCores,
    int LogicalProcessors,
    int Packages,
    int NumaNodes,
    int ProcessorGroups,
    ulong L2CacheBytes,
    ulong L3CacheBytes)
{
    private const int RelationProcessorCore = 0;
    private const int RelationCache = 2;
    private const int RelationProcessorPackage = 3;
    private const int RelationNumaNode = 4;

    public bool SmtEnabled => LogicalProcessors > PhysicalCores;

    public int ThreadsPerCore => PhysicalCores > 0
        ? Math.Max(1, LogicalProcessors / PhysicalCores)
        : 1;

    public static CpuTopology Detect()
    {
        byte[] data = QueryLogicalProcessorInformation();
        int entrySize = IntPtr.Size == 8 ? 32 : 24;
        int unionOffset = IntPtr.Size == 8 ? 16 : 8;

        int cores = 0;
        int packages = 0;
        int numaNodes = 0;
        ulong l2 = 0;
        ulong l3 = 0;

        for (int offset = 0; offset + entrySize <= data.Length; offset += entrySize)
        {
            int relationship = BitConverter.ToInt32(data, offset + IntPtr.Size);
            switch (relationship)
            {
                case RelationProcessorCore:
                    cores++;
                    break;
                case RelationCache:
                    int level = data[offset + unionOffset];
                    uint size = BitConverter.ToUInt32(data, offset + unionOffset + 4);
                    if (level == 2)
                    {
                        l2 += size;
                    }
                    else if (level == 3)
                    {
                        l3 += size;
                    }

                    break;
                case RelationProcessorPackage:
                    packages++;
                    break;
                case RelationNumaNode:
                    numaNodes++;
                    break;
            }
        }

        uint logical = GetActiveProcessorCount(0xFFFF);
        int groups = GetActiveProcessorGroupCount();
        return new CpuTopology(
            Math.Max(1, cores),
            logical > 0 ? (int)logical : Environment.ProcessorCount,
            Math.Max(1, packages),
            Math.Max(1, numaNodes),
            Math.Max(1, groups),
            l2,
            l3);
    }

    /// <summary>All logical CPUs with their physical core and efficiency class (max 64).</summary>
    public static IReadOnlyList<LogicalCpu> EnumerateLogicalCpus()
    {
        byte[] data = QueryLogicalProcessorInformation();
        int entrySize = IntPtr.Size == 8 ? 32 : 24;
        var coreMasks = new List<ulong>();

        for (int offset = 0; offset + entrySize <= data.Length; offset += entrySize)
        {
            if (BitConverter.ToInt32(data, offset + IntPtr.Size) != RelationProcessorCore)
            {
                continue;
            }

            ulong mask = IntPtr.Size == 8
                ? BitConverter.ToUInt64(data, offset)
                : BitConverter.ToUInt32(data, offset);
            coreMasks.Add(mask);
        }

        Dictionary<int, byte> efficiency = QueryEfficiencyClasses();
        uint active = GetActiveProcessorCount(0xFFFF);
        int logicalCount = Math.Min(active > 0 ? (int)active : Environment.ProcessorCount, 64);
        var result = new List<LogicalCpu>(logicalCount);

        for (int logical = 0; logical < logicalCount; logical++)
        {
            ulong bit = 1UL << logical;
            int coreIndex = -1;
            for (int core = 0; core < coreMasks.Count; core++)
            {
                if ((coreMasks[core] & bit) != 0)
                {
                    coreIndex = core;
                    break;
                }
            }

            if (coreIndex < 0)
            {
                continue;
            }

            result.Add(new LogicalCpu(
                logical,
                coreIndex,
                efficiency.TryGetValue(logical, out byte value) ? value : (byte)0));
        }

        return result;
    }

    /// <summary>Default selection: one thread per physical core before any SMT sibling.</summary>
    public static IReadOnlyList<int> DefaultCoreIndices(int count)
    {
        if (count <= 0)
        {
            return [];
        }

        IReadOnlyList<LogicalCpu> cpus = EnumerateLogicalCpus();
        if (cpus.Count == 0)
        {
            return Enumerable.Range(0, count).ToList();
        }

        return cpus
            .GroupBy(cpu => cpu.PhysicalCore)
            .Select(group => group.Min(cpu => cpu.LogicalIndex))
            .OrderBy(index => index)
            .Take(count)
            .ToList();
    }

    /// <summary>One logical CPU per physical core.</summary>
    public static IReadOnlyList<int> OneThreadPerCore()
    {
        IReadOnlyList<LogicalCpu> cpus = EnumerateLogicalCpus();
        if (cpus.Count == 0)
        {
            return Enumerable.Range(0, Math.Min(Environment.ProcessorCount, 64)).ToList();
        }

        return cpus
            .GroupBy(cpu => cpu.PhysicalCore)
            .Select(group => group.Min(cpu => cpu.LogicalIndex))
            .OrderBy(index => index)
            .ToList();
    }

    /// <summary>Logical CPUs in the highest efficiency class (P-cores on hybrid CPUs, all CPUs otherwise).</summary>
    public static IReadOnlyList<int> PerformanceCoreIndices()
    {
        IReadOnlyList<LogicalCpu> cpus = EnumerateLogicalCpus();
        if (cpus.Count == 0)
        {
            return [];
        }

        byte highest = cpus.Max(cpu => cpu.EfficiencyClass);
        return cpus
            .Where(cpu => cpu.EfficiencyClass == highest)
            .Select(cpu => cpu.LogicalIndex)
            .OrderBy(index => index)
            .ToList();
    }

    private static byte[] QueryLogicalProcessorInformation()
    {
        uint length = 0;
        GetLogicalProcessorInformation(IntPtr.Zero, ref length);
        if (length == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GetLogicalProcessorInformation returned no data.");
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformation(buffer, ref length))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetLogicalProcessorInformation failed.");
            }

            var data = new byte[length];
            Marshal.Copy(buffer, data, 0, (int)length);
            return data;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static Dictionary<int, byte> QueryEfficiencyClasses()
    {
        var result = new Dictionary<int, byte>();
        try
        {
            uint length = 0;
            GetSystemCpuSetInformation(IntPtr.Zero, 0, out length, IntPtr.Zero, 0);
            if (length == 0)
            {
                return result;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetSystemCpuSetInformation(buffer, length, out uint returned, IntPtr.Zero, 0))
                {
                    return result;
                }

                int offset = 0;
                while (offset + 32 <= returned)
                {
                    int size = Marshal.ReadInt32(buffer, offset);
                    if (size <= 0 || offset + size > returned)
                    {
                        break;
                    }

                    int type = Marshal.ReadInt32(buffer, offset + 4);
                    if (type == 0)
                    {
                        int logical = Marshal.ReadByte(buffer, offset + 14);
                        byte efficiency = Marshal.ReadByte(buffer, offset + 18);
                        result[logical] = efficiency;
                    }

                    offset += size;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Windows 7 and older: no hybrid information.
        }
        catch (DllNotFoundException)
        {
        }

        return result;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint returnedLength);

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();

    [DllImport("kernel32.dll")]
    private static extern uint GetActiveProcessorCount(ushort groupNumber);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        IntPtr information,
        uint bufferLength,
        out uint returnedLength,
        IntPtr process,
        uint flags);
}
