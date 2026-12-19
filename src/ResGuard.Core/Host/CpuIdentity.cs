using System.Runtime.Intrinsics.X86;

namespace ResGuard.Core.Host;

/// <summary>CPUID identity of the running processor.</summary>
public sealed record CpuIdentity(string Vendor, uint Family, uint Model, uint Stepping)
{
    public static CpuIdentity Detect()
    {
        if (!X86Base.IsSupported)
        {
            return new CpuIdentity("Unknown", 0, 0, 0);
        }

        (_, int ebx, int ecx, int edx) = X86Base.CpuId(0, 0);
        string vendor = VendorString(ebx, edx, ecx);

        (int eax, _, _, _) = X86Base.CpuId(1, 0);
        uint baseFamily = (uint)((eax >> 8) & 0xF);
        uint baseModel = (uint)((eax >> 4) & 0xF);
        uint family = baseFamily == 0xF ? baseFamily + (uint)((eax >> 20) & 0xFF) : baseFamily;
        uint model = baseFamily is 0x6 or 0xF
            ? baseModel | (((uint)(eax >> 16) & 0xF) << 4)
            : baseModel;
        uint stepping = (uint)eax & 0xF;

        return new CpuIdentity(vendor, family, model, stepping);
    }

    private static string VendorString(int ebx, int edx, int ecx)
    {
        Span<byte> bytes = stackalloc byte[12];
        Write(bytes, 0, ebx);
        Write(bytes, 4, edx);
        Write(bytes, 8, ecx);
        return System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static void Write(Span<byte> bytes, int offset, int value)
    {
        bytes[offset] = (byte)value;
        bytes[offset + 1] = (byte)(value >> 8);
        bytes[offset + 2] = (byte)(value >> 16);
        bytes[offset + 3] = (byte)(value >> 24);
    }
}
