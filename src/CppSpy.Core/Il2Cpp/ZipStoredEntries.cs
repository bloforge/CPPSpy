using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class ZipStoredEntries
{
    private const uint EndSignature = 0x06054B50;
    private const uint CentralSignature = 0x02014B50;
    private const uint LocalSignature = 0x04034B50;
    private const int EndSize = 22;
    private const int CentralSize = 46;
    private const int LocalSize = 30;

    public static IReadOnlyDictionary<string, (long Offset, long Length)> Find(string path)
    {
        var found = new Dictionary<string, (long, long)>(StringComparer.Ordinal);
        try
        {
            using var stream = File.OpenRead(path);
            if (Directory(stream) is not { } directory) return found;
            for (int at = 0; at + CentralSize <= directory.Length && U32(directory, at) == CentralSignature;)
            {
                int method = U16(directory, at + 10);
                long compressed = U32(directory, at + 20);
                long size = U32(directory, at + 24);
                int nameLength = U16(directory, at + 28);
                long local = U32(directory, at + 42);
                if (at + CentralSize + nameLength > directory.Length) break;
                string name = Encoding.UTF8.GetString(directory, at + CentralSize, nameLength);
                at += CentralSize + nameLength + U16(directory, at + 30) + U16(directory, at + 32);
                if (method == 0 && compressed == size && size != uint.MaxValue && local != uint.MaxValue && DataOffset(stream, local) is { } offset && offset + size <= stream.Length)
                    found.TryAdd(name, (offset, size));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return found;
        }
        return found;
    }

    private static byte[]? Directory(FileStream stream)
    {
        int tailLength = (int)Math.Min(stream.Length, EndSize + ushort.MaxValue);
        var tail = new byte[tailLength];
        stream.Seek(-tailLength, SeekOrigin.End);
        stream.ReadExactly(tail);
        for (int at = tailLength - EndSize; at >= 0; at--)
        {
            if (U32(tail, at) != EndSignature) continue;
            long size = U32(tail, at + 12);
            long offset = U32(tail, at + 16);
            if (offset + size > stream.Length) return null;
            var directory = new byte[size];
            stream.Seek(offset, SeekOrigin.Begin);
            stream.ReadExactly(directory);
            return directory;
        }
        return null;
    }

    private static long? DataOffset(FileStream stream, long local)
    {
        if (local + LocalSize > stream.Length) return null;
        Span<byte> header = stackalloc byte[LocalSize];
        stream.Seek(local, SeekOrigin.Begin);
        stream.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalSignature) return null;
        return local + LocalSize + BinaryPrimitives.ReadUInt16LittleEndian(header[26..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
    }

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
}
