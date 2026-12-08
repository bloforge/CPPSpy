using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class BundleWriter
{
    private const uint InfoAtEnd = 0x80;
    private const uint InfoCombined = 0x40;
    private const uint Lz4 = 2;
    private const int BlockSize = 128 * 1024;
    private const int CopyChunk = 1 << 20;
    private const int BlockAlign = 16;
    private const int FormatAlignedFrom = 7;

    public static Result<long> WriteTo(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements, Stream output)
    {
        if (!output.CanSeek || !output.CanWrite) return Result<long>.Fail("bundle output must be a seekable file");
        if (replacements.Keys.Any(index => (uint)index >= (uint)bundle.Entries.Count))
            return Result<long>.Fail("bundle entry index is out of range");
        try
        {
            return Write(bundle, replacements, output);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<long>.Fail($"cannot write the bundle: {exception.Message}");
        }
    }

    private static Result<long> Write(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements, Stream output)
    {
        long origin = output.Position;
        var header = new List<byte>();
        header.AddRange("UnityFS\0"u8.ToArray());
        PutBigEndian(header, bundle.FormatVersion, 4);
        AddString(header, bundle.PlayerVersion);
        AddString(header, bundle.EngineVersion);
        int totalAt = header.Count;
        PutBigEndian(header, 0, 8);
        int compressedInfoAt = header.Count;
        PutBigEndian(header, 0, 4);
        int decompressedInfoAt = header.Count;
        PutBigEndian(header, 0, 4);
        int flagsAt = header.Count;
        PutBigEndian(header, InfoAtEnd | InfoCombined | Lz4, 4);
        if (bundle.FormatVersion >= FormatAlignedFrom)
            while (header.Count % BlockAlign != 0) header.Add(0);
        output.Write(header.ToArray());

        var sink = new BlockSink(output);
        var directory = new List<(long Offset, long Size)>(bundle.Entries.Count);
        long logical = 0;
        for (int index = 0; index < bundle.Entries.Count; index++)
        {
            long size;
            if (replacements.TryGetValue(index, out var replacement))
            {
                sink.Write(replacement);
                size = replacement.Length;
            }
            else
            {
                var copied = CopyEntry(bundle, index, sink);
                if (!copied.IsOk) return Result<long>.Fail(copied.Error!);
                size = bundle.Entries[index].Size;
            }
            directory.Add((logical, size));
            logical += size;
        }
        sink.Finish();

        byte[] rawInfo = BlockInfo(bundle.Entries, sink.Blocks, directory);
        byte[] packedInfo = Lz4Encoder.Compress(rawInfo);
        bool packed = packedInfo.Length < rawInfo.Length;
        byte[] info = packed ? packedInfo : rawInfo;
        output.Write(info);

        long total = output.Position - origin;
        PutBigEndian(header, total, 8, totalAt);
        PutBigEndian(header, info.Length, 4, compressedInfoAt);
        PutBigEndian(header, rawInfo.Length, 4, decompressedInfoAt);
        PutBigEndian(header, InfoAtEnd | InfoCombined | (packed ? Lz4 : 0), 4, flagsAt);
        output.Position = origin;
        output.Write(header.ToArray());
        output.Position = origin + total;
        return Result<long>.Ok(total);
    }

    private static Result<bool> CopyEntry(UnityBundle bundle, int index, BlockSink sink)
    {
        long size = bundle.Entries[index].Size;
        for (long done = 0; done < size;)
        {
            int count = (int)Math.Min(CopyChunk, size - done);
            var read = bundle.ReadRange(index, done, count);
            if (!read.IsOk) return Result<bool>.Fail(read.Error!);
            sink.Write(read.Value!);
            done += count;
        }
        return Result<bool>.Ok(true);
    }

    private static byte[] BlockInfo(IReadOnlyList<BundleEntry> entries, IReadOnlyList<(int Size, int Stored, uint Flags)> blocks, IReadOnlyList<(long Offset, long Size)> directory)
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
            PutBigEndian(info, directory[index].Offset, 8);
            PutBigEndian(info, directory[index].Size, 8);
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

    private static void PutBigEndian(List<byte> bytes, long value, int width, int at = -1)
    {
        Span<byte> field = stackalloc byte[8];
        switch (width)
        {
            case 2: BinaryPrimitives.WriteUInt16BigEndian(field, (ushort)value); break;
            case 4: BinaryPrimitives.WriteUInt32BigEndian(field, (uint)value); break;
            default: BinaryPrimitives.WriteInt64BigEndian(field, value); break;
        }
        var slice = field[..width];
        if (at < 0)
        {
            foreach (byte item in slice) bytes.Add(item);
            return;
        }
        for (int i = 0; i < width; i++) bytes[at + i] = slice[i];
    }

    private sealed class BlockSink(Stream output)
    {
        private readonly byte[] _pending = new byte[BlockSize];
        private int _filled;

        public List<(int Size, int Stored, uint Flags)> Blocks { get; } = [];

        public void Write(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                int take = Math.Min(BlockSize - _filled, data.Length);
                data[..take].CopyTo(_pending.AsSpan(_filled));
                _filled += take;
                data = data[take..];
                if (_filled == BlockSize) Flush();
            }
        }

        public void Finish()
        {
            if (_filled > 0) Flush();
        }

        private void Flush()
        {
            byte[] packed = Lz4Encoder.Compress(_pending.AsSpan(0, _filled));
            if (packed.Length < _filled)
            {
                output.Write(packed);
                Blocks.Add((_filled, packed.Length, Lz4));
            }
            else
            {
                output.Write(_pending, 0, _filled);
                Blocks.Add((_filled, _filled, 0));
            }
            _filled = 0;
        }
    }
}
