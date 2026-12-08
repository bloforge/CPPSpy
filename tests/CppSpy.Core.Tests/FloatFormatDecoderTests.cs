using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class FloatFormatDecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void HalfValuesAreClampedAndScaledToEightBits()
    {
        byte[] data = [0x00, 0x34, 0x00, 0x3C];
        byte[] rgba = FloatFormatDecoder.RHalf(2, 1, data).Value!;

        Assert.Equal([64, 64, 64, 255], Pixel(rgba, 2, 0, 0));
        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 2, 1, 0));
    }

    [Fact]
    public void RgHalfUsesTheTwoChannelsAndNoBlue()
    {
        byte[] rgba = FloatFormatDecoder.RgHalf(1, 1, [0x00, 0x34, 0x00, 0x3C]).Value!;

        Assert.Equal([64, 255, 0, 255], rgba);
    }

    [Fact]
    public void SingleValuesBelowZeroAndAboveOneAreClampedAndNanIsBlack()
    {
        byte[] data =
        [
            0x00, 0x00, 0x80, 0x3E,
            0x9A, 0x99, 0x59, 0xBE,
            0x00, 0x00, 0x00, 0x40,
            0x00, 0x00, 0xC0, 0x7F,
        ];
        byte[] rgba = FloatFormatDecoder.RFloat(4, 1, data).Value!;

        Assert.Equal([64, 64, 64, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 3, 0));
    }

    [Fact]
    public void RgbaFloatReadsFourChannelsInOrder()
    {
        byte[] data =
        [
            0x00, 0x00, 0x80, 0x3F,
            0x00, 0x00, 0x80, 0x3E,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x80, 0x3E,
        ];
        byte[] rgba = FloatFormatDecoder.RgbaFloat(1, 1, data).Value!;

        Assert.Equal([255, 64, 0, 64], rgba);
    }

    [Fact]
    public void RgbFloatIgnoresTheAlphaSlot()
    {
        byte[] data =
        [
            0x00, 0x00, 0x80, 0x3F,
            0x00, 0x00, 0x80, 0x3E,
            0x00, 0x00, 0x00, 0x00,
        ];
        byte[] rgba = FloatFormatDecoder.RgbFloat(1, 1, data).Value!;

        Assert.Equal([255, 64, 0, 255], rgba);
    }

    [Fact]
    public void Rgb9e5UsesTheSharedExponentForEveryChannel()
    {
        byte[] rgba = FloatFormatDecoder.Rgb9e5(1, 1, [0x66, 0x00, 0x00, 0x80]).Value!;

        Assert.Equal([102, 0, 0, 255], rgba);
    }

    [Fact]
    public void ExposureScalesValuesBeforeClamping()
    {
        byte[] data = [0x00, 0x00, 0x80, 0x3E];

        Assert.Equal([64, 64, 64, 255], FloatFormatDecoder.RFloat(1, 1, data).Value!);
        Assert.Equal([255, 255, 255, 255], FloatFormatDecoder.RFloat(1, 1, data, 4f).Value!);
        Assert.Equal([32, 32, 32, 255], FloatFormatDecoder.RFloat(1, 1, data, 0.5f).Value!);
    }

    [Fact]
    public void ArgbFloatReadsAlphaFirst()
    {
        byte[] data =
        [
            0x00, 0x00, 0x80, 0x3E,
            0x00, 0x00, 0x80, 0x3F,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];

        Assert.Equal([255, 0, 0, 64], FloatFormatDecoder.ArgbFloat(1, 1, data).Value!);
    }

    [Fact]
    public void RgbaHalfKeepsItsAlphaChannel()
    {
        byte[] data = [0x00, 0x3C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x34];

        Assert.Equal([255, 0, 0, 64], FloatFormatDecoder.RgbaHalf(1, 1, data).Value!);
    }

    [Fact]
    public void ShortDataFails()
    {
        var result = FloatFormatDecoder.RFloat(4, 4, new byte[63]);

        Assert.False(result.IsOk);
        Assert.Equal("texture data is shorter than its size", result.Error);
    }
}
