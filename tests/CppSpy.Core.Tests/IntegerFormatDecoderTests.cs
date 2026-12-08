using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class IntegerFormatDecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void SixteenBitValuesAreScaledToEightBitsWithRounding()
    {
        byte[] data = [0x00, 0x80, 0xFF, 0xFF, 0x00, 0x01, 0x00, 0x02];
        byte[] rgba = IntegerFormatDecoder.Sixteen(4, 1, data).Value!;

        Assert.Equal([128, 128, 128, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([1, 1, 1, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 3, 0));
    }

    [Fact]
    public void Rg16KeepsTheTwoBytesAndHasNoBlue()
    {
        byte[] rgba = IntegerFormatDecoder.Rg16(1, 1, [0x12, 0xAB]).Value!;

        Assert.Equal([0x12, 0xAB, 0, 255], rgba);
    }

    [Fact]
    public void Rg32ReadsTwoSixteenBitChannels()
    {
        byte[] rgba = IntegerFormatDecoder.Rg32(1, 1, [0x00, 0x80, 0xFF, 0xFF]).Value!;

        Assert.Equal([128, 255, 0, 255], rgba);
    }

    [Fact]
    public void Rgb48ReadsThreeSixteenBitChannels()
    {
        byte[] rgba = IntegerFormatDecoder.Rgb48(1, 1, [0xFF, 0xFF, 0x00, 0x00, 0x00, 0x80]).Value!;

        Assert.Equal([255, 0, 128, 255], rgba);
    }

    [Fact]
    public void Rgba64KeepsAlphaFromTheFourthChannel()
    {
        byte[] rgba = IntegerFormatDecoder.Rgba64(1, 1, [0xFF, 0xFF, 0x00, 0x00, 0x00, 0x80, 0x00, 0x00]).Value!;

        Assert.Equal([255, 0, 128, 0], rgba);
    }

    [Fact]
    public void Bgr24IsReadInBlueGreenRedOrder()
    {
        var texture = new TextureInfo("strip", 2, 1, 8, 1, 1, 6, 0, string.Empty, 0, 0);
        byte[] rgba = TextureDecoder.ToRgba(texture, [1, 2, 3, 4, 5, 6]).Value!;

        Assert.Equal([3, 2, 1, 255], Pixel(rgba, 2, 0, 0));
        Assert.Equal([6, 5, 4, 255], Pixel(rgba, 2, 1, 0));
    }

    [Fact]
    public void ShortDataFails()
    {
        var result = IntegerFormatDecoder.Rg32(4, 4, new byte[63]);

        Assert.False(result.IsOk);
        Assert.Equal("texture data is shorter than its size", result.Error);
    }
}
