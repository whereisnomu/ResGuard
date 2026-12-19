namespace ResGuard.Core.Host;

public enum PeArchitecture
{
    Unknown,
    X86,
    X64,
    Arm64,
}

/// <summary>Reads the PE machine field so the injector can be declined before launch.</summary>
public static class PeInspector
{
    private const ushort DosMagic = 0x5A4D;
    private const uint PeMagic = 0x0000_4550;

    public static PeArchitecture Detect(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (!File.Exists(executablePath))
        {
            return PeArchitecture.Unknown;
        }

        try
        {
            using FileStream stream = File.OpenRead(executablePath);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 64 || reader.ReadUInt16() != DosMagic)
            {
                return PeArchitecture.Unknown;
            }

            stream.Position = 0x3C;
            int peOffset = reader.ReadInt32();
            if (peOffset <= 0 || peOffset + 6 > stream.Length)
            {
                return PeArchitecture.Unknown;
            }

            stream.Position = peOffset;
            if (reader.ReadUInt32() != PeMagic)
            {
                return PeArchitecture.Unknown;
            }

            return reader.ReadUInt16() switch
            {
                0x014C => PeArchitecture.X86,
                0x8664 => PeArchitecture.X64,
                0xAA64 => PeArchitecture.Arm64,
                _ => PeArchitecture.Unknown,
            };
        }
        catch (IOException)
        {
            return PeArchitecture.Unknown;
        }
        catch (UnauthorizedAccessException)
        {
            return PeArchitecture.Unknown;
        }
    }

    public static string Describe(PeArchitecture architecture) => architecture switch
    {
        PeArchitecture.X86 => "x86 (32-bit)",
        PeArchitecture.X64 => "x64",
        PeArchitecture.Arm64 => "ARM64",
        _ => "unknown",
    };
}
