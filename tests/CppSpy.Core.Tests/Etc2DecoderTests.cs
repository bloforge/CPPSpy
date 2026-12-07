using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class Etc2DecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void IndividualBlockMatchesEtc1()
    {
        byte[] block = [0x0F, 0x00, 0x00, 0x00, 0, 0, 0, 0];
        byte[] rgba = Etc2Decoder.Rgb(4, 4, block).Value!;

        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([255, 2, 2, 255], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void DifferentialBlockWithoutOverflowMatchesEtc1()
    {
        byte[] block = [0x80, 0x01, 0x00, 0x02, 0, 0, 0, 0];
        byte[] rgba = Etc2Decoder.Rgb(4, 4, block).Value!;

        Assert.Equal([134, 2, 2, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([134, 10, 2, 255], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void TModeUsesAnEightBitFirstColourAndAPaletteOfFour()
    {
        byte[] block = [0x07, 0x12, 0x34, 0x02, 0x00, 0x02, 0x00, 0x10];
        byte[] rgba = Etc2Decoder.Rgb(4, 4, block).Value!;

        Assert.Equal([51, 17, 34, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([54, 71, 3, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([51, 68, 0, 255], Pixel(rgba, 4, 0, 1));
    }

    [Fact]
    public void HModeUsesTheOrderedDistancePair()
    {
        byte[] block = [0x00, 0x07, 0x00, 0x02, 0x00, 0x02, 0x00, 0x10];
        byte[] rgba = Etc2Decoder.Rgb(4, 4, block).Value!;

        Assert.Equal([6, 6, 108, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([0, 0, 96, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([6, 6, 6, 255], Pixel(rgba, 4, 0, 1));
    }

    [Fact]
    public void PlanarModeInterpolatesFromTheOrigin()
    {
        byte[] block = [0x00, 0x00, 0x07, 0x02, 0, 0, 0, 0];
        byte[] rgba = Etc2Decoder.Rgb(4, 4, block).Value!;

        Assert.Equal([0, 0, 24, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([0, 0, 18, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void Rgba8AlphaWithZeroMultiplierIsTheBaseValue()
    {
        byte[] block = [0x80, 0x00, 0, 0, 0, 0, 0, 0, 0x0F, 0, 0, 0, 0, 0, 0, 0];
        byte[] rgba = Etc2Decoder.Rgba8(4, 4, block).Value!;

        Assert.Equal([2, 2, 2, 128], Pixel(rgba, 4, 0, 0));
        Assert.Equal([255, 2, 2, 128], Pixel(rgba, 4, 2, 3));
    }

    [Fact]
    public void Rgba8AlphaUsesTheModifierTableAndPixelOrder()
    {
        byte[] block = [0x80, 0x10, 0, 0, 0, 0, 0, 0x05, 0x0F, 0, 0, 0, 0, 0, 0, 0];
        byte[] rgba = Etc2Decoder.Rgba8(4, 4, block).Value!;

        Assert.Equal(133, Pixel(rgba, 4, 3, 3)[3]);
        Assert.Equal(125, Pixel(rgba, 4, 0, 0)[3]);
    }

    [Fact]
    public void PunchThroughMarksTheSecondIndexTransparent()
    {
        byte[] block = [0x80, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00];
        byte[] rgba = Etc2Decoder.Rgba1(4, 4, block).Value!;

        Assert.Equal([132, 0, 0, 0], Pixel(rgba, 4, 0, 0));
        Assert.Equal([132, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void ShortEtc2DataIsRefused()
    {
        Assert.Equal("texture data is shorter than its size", Etc2Decoder.Rgb(4, 4, new byte[7]).Error);
        Assert.Equal("texture data is shorter than its size", Etc2Decoder.Rgba8(4, 4, new byte[15]).Error);
    }

    [Fact]
    public void EveryModeAcceptsAnyBitPatternWithoutThrowing()
    {
        var random = new Random(7);
        byte[] data = new byte[16 * 64];
        for (int round = 0; round < 40; round++)
        {
            random.NextBytes(data);
            Assert.True(Etc2Decoder.Rgb(16, 16, data).IsOk);
            Assert.True(Etc2Decoder.Rgba1(16, 16, data).IsOk);
            Assert.True(Etc2Decoder.Rgba8(16, 16, data).IsOk);
        }
    }

    [Fact]
    public void CrunchedEtcFormatsAreRefusedByName() =>
        Assert.Equal("ETC_RGB4Crunched textures cannot be decoded yet", TextureDecoder.ToRgba(new TextureInfo("t", 4, 4, 64, 1, 1, 8, 0, string.Empty, 0, 0), new byte[8]).Error);
}
