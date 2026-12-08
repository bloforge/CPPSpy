using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class BundleWriter
{
    private const uint CombinedInfo = 0x40;
    private const uint PaddedStart = 0x200;
    private const uint Lz4Hc = 3;
    private const int BlockSize = 128 * 1024;
    private const int BlockAlign = 16;
    private const int FormatAlignedFrom = 7;
    private const int CopyChunk = 1 << 20;

    public static Result<long> WriteFile(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements, string outputPath, CancellationToken token = default, IProgress<long>? progress = null)
    {
        if (File.Exists(outputPath)) return Result<long>.Fail($"{Path.GetFileName(outputPath)} already exists");
        bool created = false;
        Result<long> result;
        try
        {
            using var blocks = new FileStream(outputPath + ".blocks", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 20, FileOptions.DeleteOnClose);
            using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
            created = true;
            result = WriteTo(bundle, replacements, output, blocks, token, progress);
        }
        catch (OperationCanceledException)
        {
            result = Result<long>.Fail("cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            result = Result<long>.Fail($"cannot write the bundle: {exception.Message}");
        }
        if (!result.IsOk && created) DeleteQuietly(outputPath);
        return result;
    }

    internal static Result<long> WriteTo(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements, Stream output, Stream blocks, CancellationToken token = default, IProgress<long>? progress = null)
    {
        if (!output.CanSeek || !output.CanWrite) return Result<long>.Fail("bundle output must be a seekable file");
        if (replacements.Keys.Any(index => (uint)index >= (uint)bundle.Entries.Count))
            return Result<long>.Fail("bundle entry index is out of range");
        var layout = new Layout(bundle, replacements);
        var originals = bundle.Blocks;
        var records = new List<(int Size, int Stored, uint Flags)>();
        var buffer = new byte[BlockSize];
        for (long start = 0; start < layout.Length; start += BlockSize)
        {
            token.ThrowIfCancellationRequested();
            int size = (int)Math.Min(BlockSize, layout.Length - start);
            int index = FindBlock(originals, start, size);
            if (index >= 0 && layout.IsUnchanged(start, size))
            {
                var raw = bundle.RawBlock(index);
                if (!raw.IsOk) return Result<long>.Fail(raw.Error!);
                blocks.Write(raw.Value!);
                records.Add((size, raw.Value!.Length, originals[index].Flags));
            }
            else
            {
                var read = layout.Read(start, buffer.AsSpan(0, size), bundle);
                if (!read.IsOk) return Result<long>.Fail(read.Error!);
                var packed = Lz4Encoder.Compress(buffer.AsSpan(0, size));
                if (packed.Length < size)
                {
                    blocks.Write(packed);
                    records.Add((size, packed.Length, Lz4Hc));
                }
                else
                {
                    blocks.Write(buffer, 0, size);
                    records.Add((size, size, 0));
                }
            }
            progress?.Report(start + size);
        }

        byte[] rawInfo = BlockInfo(bundle.Entries, records, layout.Offsets, layout.Sizes);
        byte[] packedInfo = Lz4Encoder.Compress(rawInfo);
        bool useLz4 = packedInfo.Length < rawInfo.Length;
        byte[] info = useLz4 ? packedInfo : rawInfo;
        uint flags = CombinedInfo | PaddedStart | (useLz4 ? Lz4Hc : 0);
        long blocksLength = blocks.Length;
        int headerLength = Header(bundle, 0, 0, 0, 0).Length;
        long dataOffset = AlignUp(headerLength + info.Length, BlockAlign);
        output.Write(Header(bundle, dataOffset + blocksLength, info.Length, rawInfo.Length, flags));
        output.Write(info);
        output.Write(new byte[dataOffset - headerLength - info.Length]);
        blocks.Position = 0;
        blocks.CopyTo(output, CopyChunk);
        return Result<long>.Ok(dataOffset + blocksLength);
    }

    private static byte[] Header(UnityBundle bundle, long total, int infoSize, int decompressedInfoSize, uint flags)
    {
        var header = new List<byte>();
        header.AddRange("UnityFS\0"u8.ToArray());
        PutBigEndian(header, bundle.FormatVersion, 4);
        AddString(header, bundle.PlayerVersion);
        AddString(header, bundle.EngineVersion);
        PutBigEndian(header, total, 8);
        PutBigEndian(header, infoSize, 4);
        PutBigEndian(header, decompressedInfoSize, 4);
        PutBigEndian(header, flags, 4);
        if (bundle.FormatVersion >= FormatAlignedFrom)
            while (header.Count % BlockAlign != 0) header.Add(0);
        return header.ToArray();
    }

    private static int FindBlock(IReadOnlyList<(long Start, int Size, uint Flags)> blocks, long start, int size)
    {
        for (int i = 0; i < blocks.Count; i++)
            if (blocks[i].Start == start && blocks[i].Size == size) return i;
        return -1;
    }

    private static long AlignUp(long value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static byte[] BlockInfo(IReadOnlyList<BundleEntry> entries, IReadOnlyList<(int Size, int Stored, uint Flags)> blocks, long[] offsets, long[] sizes)
    {
        var info = new List<byte>();
        info.AddRange(new byte[16]);
        PutBigEndian(info, blocks.Count, 4);
        foreach (var block in blocks)
        {
            PutBigEndian(info, block.Size, 4);
            PutBigEndian(info, block.Stored, 4);
            PutBigEndian(info, block.Flags, 2);
        }
        PutBigEndian(info, entries.Count, 4);
        for (int index = 0; index < entries.Count; index++)
        {
            PutBigEndian(info, offsets[index], 8);
            PutBigEndian(info, sizes[index], 8);
            PutBigEndian(info, entries[index].Flags, 4);
            AddString(info, entries[index].Name);
        }
        return info.ToArray();
    }

    private static void AddString(List<byte> bytes, string text)
    {
        bytes.AddRange(Encoding.UTF8.GetBytes(text));
        bytes.Add(0);
    }

    private static void PutBigEndian(List<byte> bytes, long value, int width)
    {
        Span<byte> field = stackalloc byte[8];
        switch (width)
        {
            case 2: BinaryPrimitives.WriteUInt16BigEndian(field, (ushort)value); break;
            case 4: BinaryPrimitives.WriteUInt32BigEndian(field, (uint)value); break;
            default: BinaryPrimitives.WriteInt64BigEndian(field, value); break;
        }
        foreach (byte item in field[..width]) bytes.Add(item);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class Layout
    {
        private readonly IReadOnlyDictionary<int, byte[]> _replacements;
        private readonly List<(long Start, long End)> _identity = [];

        public Layout(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements)
        {
            _replacements = replacements;
            var entries = bundle.Entries;
            Offsets = new long[entries.Count];
            Sizes = new long[entries.Count];
            long position = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                bool replaced = replacements.TryGetValue(i, out var replacement);
                long size = replaced ? replacement!.Length : entries[i].Size;
                position = AlignUp(position, AlignmentOf(entries[i].Offset));
                Offsets[i] = position;
                Sizes[i] = size;
                if (!replaced && size > 0 && position == entries[i].Offset) AddIdentity(position, position + size);
                position += size;
            }
            Length = position;
        }

        public long[] Offsets { get; }

        public long[] Sizes { get; }

        public long Length { get; }

        public bool IsUnchanged(long start, int size)
        {
            int low = 0;
            int high = _identity.Count - 1;
            int found = -1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (_identity[middle].Start <= start)
                {
                    found = middle;
                    low = middle + 1;
                }
                else high = middle - 1;
            }
            return found >= 0 && _identity[found].End >= start + size;
        }

        public Result<bool> Read(long start, Span<byte> destination, UnityBundle bundle)
        {
            destination.Clear();
            long end = start + destination.Length;
            int low = 0;
            int high = Offsets.Length - 1;
            int first = 0;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (Offsets[middle] <= start)
                {
                    first = middle;
                    low = middle + 1;
                }
                else high = middle - 1;
            }
            for (int i = first; i < Offsets.Length && Offsets[i] < end; i++)
            {
                long from = Math.Max(start, Offsets[i]);
                long to = Math.Min(end, Offsets[i] + Sizes[i]);
                if (to <= from) continue;
                int count = (int)(to - from);
                var target = destination.Slice((int)(from - start), count);
                if (_replacements.TryGetValue(i, out var replacement))
                {
                    replacement.AsSpan((int)(from - Offsets[i]), count).CopyTo(target);
                    continue;
                }
                var read = bundle.ReadRange(i, from - Offsets[i], count);
                if (!read.IsOk) return Result<bool>.Fail(read.Error!);
                read.Value!.CopyTo(target);
            }
            return Result<bool>.Ok(true);
        }

        private void AddIdentity(long start, long end)
        {
            if (_identity.Count > 0 && _identity[^1].End == start) _identity[^1] = (_identity[^1].Start, end);
            else _identity.Add((start, end));
        }

        private static int AlignmentOf(long offset)
        {
            if (offset == 0) return 1;
            if (offset % 4096 == 0) return 4096;
            if (offset % 16 == 0) return 16;
            return offset % 4 == 0 ? 4 : 1;
        }
    }
}
