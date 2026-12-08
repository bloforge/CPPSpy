namespace CppSpy.Core.Assets;

internal sealed class BundleBlocks
{
    private const uint CompressionMask = 0x3F;
    private const long CacheBytes = 128L << 20;

    private readonly StreamSource _source;
    private readonly (long Source, long Compressed, long Start, int Size, uint Flags)[] _blocks;
    private readonly Dictionary<int, byte[]> _cache = new();
    private readonly Queue<int> _order = new();
    private long _cached;

    public BundleBlocks(StreamSource source, long dataOffset, IReadOnlyList<(long Decompressed, long Compressed, uint Flags)> blocks)
    {
        _source = source;
        _blocks = new (long, long, long, int, uint)[blocks.Count];
        long from = dataOffset;
        long start = 0;
        for (int i = 0; i < _blocks.Length; i++)
        {
            var block = blocks[i];
            if (from < 0 || block.Compressed > source.Length - from) throw new AssetFormatException("bundle data block runs past the end of the file");
            if (block.Decompressed > Array.MaxLength) throw new AssetFormatException("bundle data block is too large to load");
            _blocks[i] = (from, block.Compressed, start, (int)block.Decompressed, block.Flags);
            from += block.Compressed;
            start += block.Decompressed;
        }
        Length = start;
    }

    public long Length { get; }

    internal IReadOnlyList<(long Start, int Size, uint Flags)> Layout() =>
        _blocks.Select(block => (block.Start, block.Size, block.Flags)).ToList();

    internal Result<byte[]> RawBlock(int index) => _source.ReadRange(_blocks[index].Source, (int)_blocks[index].Compressed);

    public Result<byte[]> Read(long offset, long count)
    {
        if (offset < 0 || count < 0 || offset > Length - count) return Result<byte[]>.Fail("the range asked for is outside the bundle");
        if (count > Array.MaxLength) return Result<byte[]>.Fail("the range asked for is too large to load");
        var output = new byte[count];
        if (count == 0) return Result<byte[]>.Ok(output);
        int first = BlockAt(offset);
        int last = BlockAt(offset + count - 1);
        try
        {
            if (first == last) Copy(first, offset, output, keep: true);
            else Parallel.For(first, last + 1, i => Copy(i, offset, output, keep: last - first < 8));
            return Result<byte[]>.Ok(output);
        }
        catch (AssetFormatException exception)
        {
            return Result<byte[]>.Fail(exception.Message);
        }
        catch (AggregateException exception) when (exception.InnerExceptions[0] is AssetFormatException inner)
        {
            return Result<byte[]>.Fail(inner.Message);
        }
    }

    internal static byte[] Decompress(ReadOnlySpan<byte> compressed, int size, uint flags)
    {
        switch (flags & CompressionMask)
        {
            case 0:
                if (compressed.Length != size) throw new AssetFormatException("uncompressed bundle block has mismatched sizes");
                return compressed.ToArray();
            case 1:
                return LzmaDecoder.Decompress(compressed, size);
            case 2:
            case 3:
                return Lz4Decoder.Decompress(compressed, size);
            default:
                throw new AssetFormatException("bundle uses an unknown compression");
        }
    }

    private int BlockAt(long offset)
    {
        int low = 0;
        int high = _blocks.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) >>> 1;
            if (_blocks[middle].Start <= offset) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    private void Copy(int index, long offset, byte[] output, bool keep)
    {
        var block = _blocks[index];
        long from = Math.Max(offset, block.Start);
        long to = Math.Min(offset + output.Length, block.Start + block.Size);
        if (to <= from) return;
        if ((block.Flags & CompressionMask) == 0)
        {
            if (block.Compressed != block.Size) throw new AssetFormatException("uncompressed bundle block has mismatched sizes");
            Raw(block.Source + from - block.Start, (int)(to - from)).CopyTo(output, from - offset);
            return;
        }
        Block(index, keep).AsSpan((int)(from - block.Start), (int)(to - from)).CopyTo(output.AsSpan((int)(from - offset)));
    }

    private byte[] Block(int index, bool keep)
    {
        lock (_cache)
            if (_cache.TryGetValue(index, out var known)) return known;
        var block = _blocks[index];
        var data = Decompress(Raw(block.Source, (int)block.Compressed), block.Size, block.Flags);
        if (!keep && data.Length < CacheBytes / 8) return data;
        lock (_cache)
        {
            if (!_cache.TryAdd(index, data)) return data;
            _order.Enqueue(index);
            _cached += data.Length;
            while (_cached > CacheBytes && _order.Count > 1)
            {
                _cache.Remove(_order.Dequeue(), out var old);
                _cached -= old!.Length;
            }
        }
        return data;
    }

    private byte[] Raw(long offset, int count)
    {
        var read = _source.ReadRange(offset, count);
        return read.IsOk ? read.Value! : throw new AssetFormatException(read.Error!);
    }
}
