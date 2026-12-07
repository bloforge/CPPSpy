namespace CppSpy.Core.Assets;

public sealed record BundleEntry(string Name, long Size, long Offset, uint Flags);

public sealed class UnityBundle
{
    private const uint CompressionMask = 0x3F;
    private const uint BlockInfoAtEnd = 0x80;
    private const uint BlockInfoPadding = 0x200;
    private const int BlockRecordSize = 10;
    private const int DirectoryRecordSize = 21;

    private readonly byte[] _data;

    private UnityBundle(string signature, uint formatVersion, string playerVersion, string engineVersion, byte[] data, IReadOnlyList<BundleEntry> entries)
    {
        Signature = signature;
        FormatVersion = formatVersion;
        PlayerVersion = playerVersion;
        EngineVersion = engineVersion;
        _data = data;
        Entries = entries;
    }

    public string Signature { get; }

    public uint FormatVersion { get; }

    public string PlayerVersion { get; }

    public string EngineVersion { get; }

    public IReadOnlyList<BundleEntry> Entries { get; }

    public static Result<UnityBundle> Open(byte[] file)
    {
        try { return Result<UnityBundle>.Ok(Parse(file)); }
        catch (AssetFormatException exception)
        {
            return Result<UnityBundle>.Fail(exception.Message);
        }
    }

    public Result<byte[]> Read(int index)
    {
        if ((uint)index >= (uint)Entries.Count) return Result<byte[]>.Fail("bundle entry index is out of range");
        var entry = Entries[index];
        return Result<byte[]>.Ok(_data.AsSpan((int)entry.Offset, (int)entry.Size).ToArray());
    }

    public Result<byte[]> ReadRange(int index, long offset, int count)
    {
        if ((uint)index >= (uint)Entries.Count) return Result<byte[]>.Fail("bundle entry index is out of range");
        var entry = Entries[index];
        if (offset < 0 || count < 0 || offset > entry.Size - count) return Result<byte[]>.Fail($"the range asked for is outside '{entry.Name}'");
        return Result<byte[]>.Ok(_data.AsSpan((int)(entry.Offset + offset), count).ToArray());
    }

    private static UnityBundle Parse(byte[] file)
    {
        var header = new ByteCursor(file, 0, file.Length, true);
        string signature = header.ReadNullTerminated();
        if (signature != "UnityFS") throw new AssetFormatException($"'{signature}' bundles are not supported");
        uint formatVersion = header.ReadUInt32();
        string playerVersion = header.ReadNullTerminated();
        string engineVersion = header.ReadNullTerminated();
        long totalSize = header.ReadInt64();
        long compressedInfoSize = header.ReadUInt32();
        long decompressedInfoSize = header.ReadUInt32();
        uint flags = header.ReadUInt32();
        if (formatVersion >= 7) header.Position = (int)AlignUp16(header.Position);

        if (totalSize < 0 || totalSize > file.Length) throw new AssetFormatException("bundle is truncated");
        long fileEnd = totalSize == 0 ? file.Length : totalSize;
        bool infoAtEnd = (flags & BlockInfoAtEnd) != 0;
        long infoOffset = infoAtEnd ? fileEnd - compressedInfoSize : header.Position;
        if (infoOffset < 0 || compressedInfoSize > file.Length || infoOffset + compressedInfoSize > file.Length)
            throw new AssetFormatException("bundle block info runs past the end of the file");

        byte[] info = Decompress(file, infoOffset, compressedInfoSize, decompressedInfoSize, flags);
        var (blocks, entries) = ReadBlockAndDirectoryInfo(info);

        long dataOffset = header.Position + (infoAtEnd ? 0 : compressedInfoSize);
        if ((flags & BlockInfoPadding) != 0) dataOffset = AlignUp16(dataOffset);
        byte[] data = DecompressBlocks(file, dataOffset, blocks);

        foreach (var entry in entries)
            if (entry.Offset < 0 || entry.Size < 0 || entry.Offset > data.Length - entry.Size)
                throw new AssetFormatException($"bundle entry '{entry.Name}' runs past the data");

        return new UnityBundle(signature, formatVersion, playerVersion, engineVersion, data, entries);
    }

    private static (List<(long Decompressed, long Compressed, uint Flags)> Blocks, List<BundleEntry> Entries) ReadBlockAndDirectoryInfo(byte[] info)
    {
        var cursor = new ByteCursor(info, 0, info.Length, true);
        cursor.Skip(16);

        int blockCount = cursor.ReadInt32();
        if (blockCount < 0 || (long)blockCount * BlockRecordSize > cursor.Remaining) throw new AssetFormatException("bundle block count is out of range");
        var blocks = new List<(long, long, uint)>(blockCount);
        for (int i = 0; i < blockCount; i++)
        {
            long decompressed = cursor.ReadUInt32();
            long compressed = cursor.ReadUInt32();
            uint blockFlags = cursor.ReadUInt16();
            blocks.Add((decompressed, compressed, blockFlags));
        }

        int directoryCount = cursor.ReadInt32();
        if (directoryCount < 0 || (long)directoryCount * DirectoryRecordSize > cursor.Remaining) throw new AssetFormatException("bundle entry count is out of range");
        var entries = new List<BundleEntry>(directoryCount);
        for (int i = 0; i < directoryCount; i++)
        {
            long offset = cursor.ReadInt64();
            long size = cursor.ReadInt64();
            uint entryFlags = cursor.ReadUInt32();
            string name = cursor.ReadNullTerminated();
            entries.Add(new BundleEntry(name, size, offset, entryFlags));
        }
        return (blocks, entries);
    }

    private static byte[] DecompressBlocks(byte[] file, long dataOffset, List<(long Decompressed, long Compressed, uint Flags)> blocks)
    {
        long total = 0;
        foreach (var block in blocks)
        {
            total += block.Decompressed;
            if (total > Array.MaxLength) throw new AssetFormatException("bundle is too large to load");
        }

        var data = new byte[total];
        long source = dataOffset;
        long destination = 0;
        var places = new (long Source, long Destination)[blocks.Count];
        for (int i = 0; i < places.Length; i++)
        {
            if (source < 0 || blocks[i].Compressed > file.Length - source)
                throw new AssetFormatException("bundle data block runs past the end of the file");
            places[i] = (source, destination);
            source += blocks[i].Compressed;
            destination += blocks[i].Decompressed;
        }
        try
        {
            Parallel.For(0, places.Length, i => Decompress(file, places[i].Source, blocks[i].Compressed, blocks[i].Decompressed, blocks[i].Flags).CopyTo(data, places[i].Destination));
        }
        catch (AggregateException exception) when (exception.InnerExceptions[0] is AssetFormatException first)
        {
            throw new AssetFormatException(first.Message);
        }
        return data;
    }

    private static byte[] Decompress(byte[] file, long offset, long compressedSize, long decompressedSize, uint flags)
    {
        var compressed = file.AsSpan((int)offset, (int)compressedSize);
        switch (flags & CompressionMask)
        {
            case 0:
                if (compressedSize != decompressedSize) throw new AssetFormatException("uncompressed bundle block has mismatched sizes");
                return compressed.ToArray();
            case 2:
            case 3:
                return Lz4Decoder.Decompress(compressed, (int)decompressedSize);
            case 1:
                return LzmaDecoder.Decompress(compressed, (int)decompressedSize);
            default:
                throw new AssetFormatException("bundle uses an unknown compression");
        }
    }

    private static long AlignUp16(long value) => (value + 15) & ~15L;
}
