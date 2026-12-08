namespace CppSpy.Core.Assets;

public sealed record BundleEntry(string Name, long Size, long Offset, uint Flags);

public sealed class UnityBundle
{
    private const uint BlockInfoAtEnd = 0x80;
    private const uint BlockInfoPadding = 0x200;
    private const int BlockRecordSize = 10;
    private const int DirectoryRecordSize = 21;
    private const int MaxHeaderBytes = 1024;
    private const int MaxInfoBytes = 256 << 20;

    private readonly BundleBlocks _data;

    private UnityBundle(string signature, uint formatVersion, string playerVersion, string engineVersion, BundleBlocks data, IReadOnlyList<BundleEntry> entries)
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

    public static Result<UnityBundle> Open(byte[] file) => Open(StreamSource.FromBytes("bundle", file));

    public static Result<UnityBundle> Open(StreamSource file)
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
        return _data.Read(entry.Offset, entry.Size);
    }

    internal IReadOnlyList<(long Start, int Size, uint Flags)> Blocks => _data.Layout();

    internal Result<byte[]> RawBlock(int index) => _data.RawBlock(index);

    public Result<byte[]> ReadRange(int index, long offset, int count)
    {
        if ((uint)index >= (uint)Entries.Count) return Result<byte[]>.Fail("bundle entry index is out of range");
        var entry = Entries[index];
        if (offset < 0 || count < 0 || offset > entry.Size - count) return Result<byte[]>.Fail($"the range asked for is outside '{entry.Name}'");
        return _data.Read(entry.Offset + offset, count);
    }

    private static byte[] Take(StreamSource file, long offset, long count)
    {
        var read = file.ReadRange(offset, (int)count);
        return read.IsOk ? read.Value! : throw new AssetFormatException(read.Error!);
    }

    private static UnityBundle Parse(StreamSource file)
    {
        byte[] start = Take(file, 0, Math.Min(MaxHeaderBytes, file.Length));
        var header = new ByteCursor(start, 0, start.Length, true);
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

        if (compressedInfoSize > MaxInfoBytes || decompressedInfoSize > MaxInfoBytes) throw new AssetFormatException("bundle block info is too large");
        byte[] info = BundleBlocks.Decompress(Take(file, infoOffset, compressedInfoSize), (int)decompressedInfoSize, flags);
        var (blocks, entries) = ReadBlockAndDirectoryInfo(info);

        long dataOffset = header.Position + (infoAtEnd ? 0 : compressedInfoSize);
        if ((flags & BlockInfoPadding) != 0) dataOffset = AlignUp16(dataOffset);
        var data = new BundleBlocks(file, dataOffset, blocks);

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

    private static long AlignUp16(long value) => (value + 15) & ~15L;
}
