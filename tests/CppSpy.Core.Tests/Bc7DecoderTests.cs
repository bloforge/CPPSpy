using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class Bc7DecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void ModeSixInterpolatesEightBitEndpointsWithSixtyFourthWeights()
    {
        byte[] block = [0x40, 0xC0, 0x1F, 0x00, 0x00, 0x00, 0x00, 0x7F, 0x80, 0x0F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        byte[] rgba = Bc7Decoder.Decode(4, 4, block).Value!;

        Assert.Equal([0, 0, 0, 0], Pixel(rgba, 4, 0, 0));
        Assert.Equal([135, 0, 0, 135], Pixel(rgba, 4, 1, 0));
        Assert.Equal([254, 0, 0, 254], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void ModeThreeSplitsThePixelsIntoTwoSubsetsWithTheirOwnAnchors()
    {
        byte[] block = [0x08, 0x00, 0xFE, 0x80, 0x3F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x58, 0x00, 0x00, 0x80];
        byte[] rgba = Bc7Decoder.Decode(4, 4, block).Value!;

        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([254, 0, 0, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([171, 0, 0, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([83, 0, 0, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void ModeFiveRotationSwapsAlphaWithRed()
    {
        byte[] block = [0x60, 0x80, 0x3F, 0x00, 0x00, 0x00, 0x00, 0xFC, 0x1B, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        byte[] rgba = Bc7Decoder.Decode(4, 4, block).Value!;

        Assert.Equal([0, 0, 0, 0], Pixel(rgba, 4, 0, 0));
        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void ReservedModeEightDecodesToTransparentBlack()
    {
        byte[] block = new byte[16];
        byte[] rgba = Bc7Decoder.Decode(4, 4, block).Value!;

        Assert.All(Enumerable.Range(0, 16), pixel => Assert.Equal([0, 0, 0, 0], Pixel(rgba, 4, pixel % 4, pixel / 4)));
    }

    [Fact]
    public void ShortDataFails()
    {
        var result = Bc7Decoder.Decode(8, 4, new byte[16]);

        Assert.False(result.IsOk);
        Assert.Equal("texture data is shorter than its size", result.Error);
    }
}
