using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class PackedDxtDecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void Rgb565ExpandsEachChannelToEightBits()
    {
        byte[] data = [0x00, 0xF8, 0xE0, 0x07, 0x1F, 0x00];
        byte[] rgba = PackedDecoder.Rgb565(3, 1, data).Value!;

        Assert.Equal([255, 0, 0, 255], Pixel(rgba, 3, 0, 0));
        Assert.Equal([0, 255, 0, 255], Pixel(rgba, 3, 1, 0));
        Assert.Equal([0, 0, 255, 255], Pixel(rgba, 3, 2, 0));
    }

    [Fact]
    public void Argb4444PutsAlphaInTheTopNibble() =>
        Assert.Equal([170, 187, 204, 136], PackedDecoder.Argb4444(1, 1, [0xBC, 0x8A]).Value!);

    [Fact]
    public void Rgba4444PutsRedInTheTopNibble() =>
        Assert.Equal([170, 187, 204, 136], PackedDecoder.Rgba4444(1, 1, [0xC8, 0xAB]).Value!);

    [Fact]
    public void HalfFloatChannelsAreClampedToZeroAndOne() =>
        Assert.Equal([255, 0, 255, 0], PackedDecoder.RgbaHalf(1, 1, [0x00, 0x40, 0x00, 0xBC, 0x00, 0x3C, 0x00, 0x00]).Value!);

    [Fact]
    public void PackedFormatsRefuseShortData() =>
        Assert.Equal("texture data is shorter than its size", PackedDecoder.Rgb565(2, 2, new byte[7]).Error);

    [Fact]
    public void PackedFormatsRefuseATextureTooLargeToDecode() =>
        Assert.Equal("texture is too large to decode", PackedDecoder.Rgb565(50000, 50000, new byte[8]).Error);

    [Fact]
    public void Dxt1FourColourBlockInterpolatesTwoThirds()
    {
        byte[] block = [0x00, 0xF8, 0x1F, 0x00, 0xE4, 0, 0, 0];
        byte[] rgba = DxtDecoder.Dxt1(4, 4, block).Value!;

        Assert.Equal([255, 0, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([0, 0, 255, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([170, 0, 85, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([85, 0, 170, 255], Pixel(rgba, 4, 3, 0));
    }

    [Fact]
    public void Dxt1ThreeColourBlockHasATransparentIndex()
    {
        byte[] block = [0x1F, 0x00, 0x00, 0xF8, 0xE0, 0, 0, 0];
        byte[] rgba = DxtDecoder.Dxt1(4, 4, block).Value!;

        Assert.Equal([0, 0, 255, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([127, 0, 127, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([0, 0, 0, 0], Pixel(rgba, 4, 3, 0));
    }

    [Fact]
    public void Dxt5EightAlphaModeInterpolatesSevenths()
    {
        byte[] block = [255, 0, 0x88, 0x0E, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0];
        byte[] rgba = DxtDecoder.Dxt5(4, 4, block).Value!;

        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal(0, Pixel(rgba, 4, 1, 0)[3]);
        Assert.Equal(218, Pixel(rgba, 4, 2, 0)[3]);
        Assert.Equal(36, Pixel(rgba, 4, 3, 0)[3]);
    }

    [Fact]
    public void Dxt5SixAlphaModeAddsZeroAndFullAlpha()
    {
        byte[] block = [0, 0xFF, 0xF2, 0x0B, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0];
        byte[] rgba = DxtDecoder.Dxt5(4, 4, block).Value!;

        Assert.Equal(51, Pixel(rgba, 4, 0, 0)[3]);
        Assert.Equal(0, Pixel(rgba, 4, 1, 0)[3]);
        Assert.Equal(255, Pixel(rgba, 4, 2, 0)[3]);
        Assert.Equal(204, Pixel(rgba, 4, 3, 0)[3]);
    }

    [Fact]
    public void DxtRefusesShortBlocks()
    {
        Assert.False(DxtDecoder.Dxt1(8, 8, new byte[31]).IsOk);
        Assert.False(DxtDecoder.Dxt5(8, 8, new byte[63]).IsOk);
    }
}
