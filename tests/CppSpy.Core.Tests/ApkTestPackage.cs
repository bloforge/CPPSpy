using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CppSpy.Core.Tests;

internal sealed record PackageEntry(string Name, ushort Method, long DataOffset, long CompressedSize, long Size);

internal static class ApkTestPackage
{
    public static byte[] Build(params (string Name, byte[] Data, bool Deflated)[] files)
    {
        using var output = new MemoryStream();
        using var central = new MemoryStream();
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        using (var directory = new BinaryWriter(central, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var (name, data, deflated) in files)
            {
                byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                byte[] packed = deflated ? Deflate(data) : data;
                ushort method = deflated ? (ushort)8 : (ushort)0;
                uint crc = Crc(data);
                long offset = output.Length;
                writer.Write(0x04034B50u);
                writer.Write((ushort)20);
                writer.Write((ushort)0);
                writer.Write(method);
                writer.Write((ushort)0);
                writer.Write((ushort)0x21);
                writer.Write(crc);
                writer.Write((uint)packed.Length);
                writer.Write((uint)data.Length);
                writer.Write((ushort)nameBytes.Length);
                writer.Write((ushort)0);
                writer.Write(nameBytes);
                writer.Write(packed);

                directory.Write(0x02014B50u);
                directory.Write((ushort)20);
                directory.Write((ushort)20);
                directory.Write((ushort)0);
                directory.Write(method);
                directory.Write((ushort)0);
                directory.Write((ushort)0x21);
                directory.Write(crc);
                directory.Write((uint)packed.Length);
                directory.Write((uint)data.Length);
                directory.Write((ushort)nameBytes.Length);
                directory.Write((ushort)0);
                directory.Write((ushort)0);
                directory.Write((ushort)0);
                directory.Write((ushort)0);
                directory.Write(0u);
                directory.Write((uint)offset);
                directory.Write(nameBytes);
            }
            writer.Flush();
            directory.Flush();
        }
        long cdOffset = output.Length;
        byte[] cd = central.ToArray();
        output.Write(cd);
        var end = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(end, 0x06054B50);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(8), (ushort)files.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(10), (ushort)files.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(12), (uint)cd.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(16), (uint)cdOffset);
        output.Write(end);
        return output.ToArray();
    }

    public static List<PackageEntry> Entries(byte[] package)
    {
        int end = package.Length - 22;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(end + 10));
        int at = (int)BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(end + 16));
        var entries = new List<PackageEntry>();
        for (int i = 0; i < count; i++)
        {
            ushort method = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(at + 10));
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(at + 20));
            long size = BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(at + 24));
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(at + 28));
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(at + 30));
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(at + 32));
            long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(at + 42));
            string name = Encoding.UTF8.GetString(package, at + 46, nameLength);
            int local = (int)localOffset;
            int localName = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(local + 26));
            int localExtra = BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(local + 28));
            entries.Add(new PackageEntry(name, method, local + 30 + localName + localExtra, compressed, size));
            at += 46 + nameLength + extraLength + commentLength;
        }
        return entries;
    }

    public static byte[] ReadEntry(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry(name)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    public static byte[] Bytes(int length, byte seed)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++) bytes[i] = (byte)(seed + i * 31);
        return bytes;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
        return output.ToArray();
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte item in data)
        {
            crc ^= item;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
