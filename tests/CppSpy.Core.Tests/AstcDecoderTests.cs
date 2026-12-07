using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AstcDecoderTests
{
    private static readonly byte[] Magenta = [255, 0, 255, 255];

    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    private static byte[] Repeat(byte[] pixel, int count)
    {
        var all = new List<byte>();
        for (int i = 0; i < count; i++) all.AddRange(pixel);
        return all.ToArray();
    }

    [Fact]
    public void VoidExtentFillsTheBlockWithItsColour()
    {
        byte[] block = [0xFC, 0x01, 0, 0, 0, 0, 0, 0, 0, 0x80, 0, 0x40, 0, 0x20, 0, 0xFF];
        byte[] rgba = AstcDecoder.Decode(4, 4, 4, 4, block).Value!;

        Assert.Equal(Repeat([128, 64, 32, 255], 16), rgba);
    }

    [Fact]
    public void ReservedBlockModeIsMagenta() =>
        Assert.Equal(Repeat(Magenta, 16), AstcDecoder.Decode(4, 4, 4, 4, new byte[16]).Value!);

    [Fact]
    public void HdrVoidExtentIsMagenta()
    {
        byte[] block = [0xFC, 0x03, 0, 0, 0, 0, 0, 0, 0, 0x80, 0, 0x40, 0, 0x20, 0, 0xFF];

        Assert.Equal(Repeat(Magenta, 16), AstcDecoder.Decode(4, 4, 4, 4, block).Value!);
    }

    [Fact]
    public void SinglePlaneLuminanceBlockSelectsEndpointsByWeight()
    {
        byte[] block = [0x41, 0x00, 0x80, 0x00, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x80];
        byte[] rgba = AstcDecoder.Decode(4, 4, 4, 4, block).Value!;

        Assert.Equal([128, 128, 128, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([64, 64, 64, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([64, 64, 64, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void LuminanceAlphaBlockUsesTheAlphaEndpoints()
    {
        byte[] block = [0x41, 0x80, 0x80, 0x00, 0x41, 0xFE, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0x80];
        byte[] rgba = AstcDecoder.Decode(4, 4, 4, 4, block).Value!;

        Assert.Equal([128, 128, 128, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([64, 64, 64, 32], Pixel(rgba, 4, 2, 2));
    }

    [Fact]
    public void HdrEndpointModeIsMagenta()
    {
        byte[] block = [0x41, 0x40, 0x80, 0x00, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x80];

        Assert.Equal(Repeat(Magenta, 16), AstcDecoder.Decode(4, 4, 4, 4, block).Value!);
    }

    [Fact]
    public void BlockGridCropsAtTheTextureEdge()
    {
        byte[] block = [0xFC, 0x01, 0, 0, 0, 0, 0, 0, 0, 0x80, 0, 0x40, 0, 0x20, 0, 0xFF];
        byte[] rgba = AstcDecoder.Decode(3, 2, 4, 4, block).Value!;

        Assert.Equal(3 * 2 * 4, rgba.Length);
        Assert.Equal([128, 64, 32, 255], Pixel(rgba, 3, 2, 1));
    }

    [Fact]
    public void ShortAstcDataIsRefused() =>
        Assert.Equal("texture data is shorter than its size", AstcDecoder.Decode(8, 8, 4, 4, new byte[31]).Error);

    [Fact]
    public void AnyBitPatternDecodesWithoutThrowing()
    {
        var random = new Random(11);
        int[][] sizes = [[4, 4], [5, 5], [6, 6], [8, 8], [10, 10], [12, 12], [6, 5], [12, 10]];
        byte[] data = new byte[16 * 64];
        for (int round = 0; round < 30; round++)
        {
            random.NextBytes(data);
            foreach (var size in sizes)
            {
                var result = AstcDecoder.Decode(32, 32, size[0], size[1], data);
                Assert.True(result.IsOk, result.Error);
            }
        }
    }

    [Fact]
    public void BlockSizesOutsideTheSpecAreRefused() =>
        Assert.False(AstcDecoder.Decode(4, 4, 13, 4, new byte[16]).IsOk);
}
