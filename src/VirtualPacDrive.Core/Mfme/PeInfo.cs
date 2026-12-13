using System.Buffers.Binary;
using System.Text;

namespace VirtualPacDrive.Core.Mfme;

/// <summary>The few facts about a Windows program or DLL file this program needs: 32 or 64 bit, and which functions a DLL exports.</summary>
public sealed record PeInfo(ushort Machine, bool IsDll, IReadOnlyList<string> Exports)
{
    public const ushort MachineI386 = 0x014C;
    public const ushort MachineAmd64 = 0x8664;

    public bool Is64Bit => Machine == MachineAmd64;

    public bool Is32Bit => Machine == MachineI386;

    public string Bits => Is64Bit ? "64-bit" : Is32Bit ? "32-bit" : $"machine 0x{Machine:X4}";

    public bool HasExport(string name) => Exports.Contains(name, StringComparer.Ordinal);

    /// <summary>Reads the PE headers (and the export names of DLLs up to 16 MB); null when the file is not a PE file or cannot be read.</summary>
    public static PeInfo? TryRead(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            if (length < 0x100)
            {
                return null;
            }

            var head = new byte[4096];
            int read = stream.Read(head, 0, head.Length);
            if (read < 0x100 || head[0] != 'M' || head[1] != 'Z')
            {
                return null;
            }

            int pe = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(0x3C));
            if (pe <= 0 || pe + 24 > read || head[pe] != 'P' || head[pe + 1] != 'E')
            {
                return null;
            }

            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(pe + 4));
            ushort characteristics = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(pe + 22));
            bool isDll = (characteristics & 0x2000) != 0;

            var exports = isDll && length <= 16 * 1024 * 1024 ? ReadExports(path) : [];
            return new PeInfo(machine, isDll, exports);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    // A damaged or cut-off file must never throw: it is simply a DLL without (readable) exports, which is what the loader sees too.
    private static List<string> ReadExports(string path)
    {
        var result = new List<string>();
        try
        {
            ReadExportsInto(File.ReadAllBytes(path), result);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or OverflowException)
        {
            result.Clear();
        }

        return result;
    }

    private static void ReadExportsInto(byte[] data, List<string> result)
    {
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        int sections = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        int optional = pe + 24;
        bool pe32Plus = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(optional)) == 0x20B;
        int directory = optional + (pe32Plus ? 112 : 96);
        uint exportRva = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(directory));
        if (exportRva == 0)
        {
            return;
        }

        int sectionTable = optional + optionalSize;

        int Offset(uint rva)
        {
            for (int i = 0; i < sections; i++)
            {
                int s = sectionTable + i * 40;
                uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(s + 8));
                uint virtualAddress = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(s + 12));
                uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(s + 16));
                uint rawPointer = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(s + 20));
                if (rva >= virtualAddress && rva < virtualAddress + Math.Max(virtualSize, rawSize))
                {
                    return (int)(rva - virtualAddress + rawPointer);
                }
            }

            throw new InvalidDataException("bad RVA");
        }

        int export = Offset(exportRva);
        int nameCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(export + 24));
        int names = Offset(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(export + 32)));
        for (int i = 0; i < nameCount && i < 4096; i++)
        {
            int nameOffset = Offset(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(names + 4 * i)));
            int end = Array.IndexOf(data, (byte)0, nameOffset);
            result.Add(Encoding.ASCII.GetString(data, nameOffset, end - nameOffset));
        }
    }
}
