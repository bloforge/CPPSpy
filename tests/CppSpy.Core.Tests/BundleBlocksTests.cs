using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class BundleBlocksTests
{
    private static byte[] Pattern(int length, int seed)
    {
        var bytes = new byte[length];
        for (int i = 0; i < length; i++) bytes[i] = (byte)((i * 7 + seed) % 251);
        return bytes;
    }

    private static BundleBlocks Stored(params byte[][] parts)
    {
        var file = parts.SelectMany(part => part).ToArray();
        var blocks = parts.Select(part => ((long)part.Length, (long)part.Length, 0u)).ToList();
        return new BundleBlocks(StreamSource.FromBytes("data", file), 0, blocks);
    }

    [Fact]
    public void ReadsARangeAcrossStoredBlocks()
    {
        var first = Pattern(100, 1);
        var second = Pattern(50, 2);
        var data = Stored(first, second);
        var read = data.Read(90, 20);
        Assert.True(read.IsOk, read.Error);
        Assert.Equal(first[90..].Concat(second[..10]), read.Value!);
        Assert.Equal(150, data.Length);
    }

    [Fact]
    public void ReadsARangeAcrossLz4Blocks()
    {
        var parts = Enumerable.Range(0, 12).Select(i => Pattern(4096, i)).ToArray();
        var packed = parts.Select(part => Lz4Encoder.Compress(part)).ToArray();
        var file = packed.SelectMany(part => part).ToArray();
        var blocks = packed.Select(part => (4096L, (long)part.Length, 2u)).ToList();
        var data = new BundleBlocks(StreamSource.FromBytes("data", file), 0, blocks);
        var whole = parts.SelectMany(part => part).ToArray();
        var read = data.Read(1000, 40000);
        Assert.True(read.IsOk, read.Error);
        Assert.Equal(whole[1000..41000], read.Value!);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, -1)]
    [InlineData(140, 11)]
    public void RefusesARangeOutsideTheData(long offset, long count)
    {
        var read = Stored(Pattern(100, 1), Pattern(50, 2)).Read(offset, count);
        Assert.False(read.IsOk);
    }

    [Fact]
    public void RefusesABlockThatRunsPastTheFile()
    {
        var source = StreamSource.FromBytes("data", new byte[10]);
        Assert.Throws<AssetFormatException>(() => new BundleBlocks(source, 4, [(10L, 10L, 0u)]));
    }

    [Fact]
    public void ReportsABrokenLz4BlockAsAFailure()
    {
        var file = new byte[] { 0xF0, 0x01, 0x02 };
        var data = new BundleBlocks(StreamSource.FromBytes("data", file), 0, [(64L, 3L, 2u)]);
        var read = data.Read(0, 8);
        Assert.False(read.IsOk);
        Assert.Contains("lz4", read.Error);
    }

    [Fact]
    public void ReportsAStoredBlockWithMismatchedSizes()
    {
        var data = new BundleBlocks(StreamSource.FromBytes("data", new byte[20]), 0, [(16L, 20L, 0u)]);
        Assert.False(data.Read(0, 4).IsOk);
    }
}
