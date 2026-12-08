using System.Buffers.Binary;
using System.IO.Compression;

namespace CppSpy.Core.Assets;

public static class FsbVorbisSetups
{
    private const string ResourceName = "FsbVorbisSetups.gz";

    private static readonly Lazy<IReadOnlyDictionary<uint, byte[]>> Table = new(Load);

    public static Result<byte[]> Find(uint crc)
    {
        if (Table.Value.TryGetValue(crc, out var setup)) return Result<byte[]>.Ok(setup);
        return Result<byte[]>.Fail($"no vorbis setup header for fsb crc 0x{crc:X8}");
    }

    internal static IReadOnlyDictionary<uint, byte[]> Parse(byte[] raw)
    {
        var table = new Dictionary<uint, byte[]>();
        if (raw.Length < 4) return table;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        long at = 4;
        for (uint i = 0; i < count && at + 8 <= raw.Length; i++)
        {
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)at));
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)at + 4));
            at += 8;
            if (length > raw.Length - at) break;
            table[crc] = raw.AsSpan((int)at, (int)length).ToArray();
            at += length;
        }
        return table;
    }

    private static IReadOnlyDictionary<uint, byte[]> Load()
    {
        using var stream = typeof(FsbVorbisSetups).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return new Dictionary<uint, byte[]>();
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        gzip.CopyTo(raw);
        return Parse(raw.ToArray());
    }
}
