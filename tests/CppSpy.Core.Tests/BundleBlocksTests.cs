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
}
