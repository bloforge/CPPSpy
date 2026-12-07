using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class EtcDecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void IndividualBlockSplitsIntoSideBySideSubblocks()
    {
        byte[] block = [0x0F, 0x00, 0x00, 0x00, 0, 0, 0, 0];
        byte[] rgba = EtcDecoder.Etc1ToRgba(4, 4, block).Value!;

        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 1, 3));
        Assert.Equal([255, 2, 2, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([255, 2, 2, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void FlipBitSplitsTheBlockTopAndBottom()
    {
        byte[] block = [0x0F, 0x00, 0x00, 0x01, 0, 0, 0, 0];
        byte[] rgba = EtcDecoder.Etc1ToRgba(4, 4, block).Value!;

        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 3, 1));
        Assert.Equal([255, 2, 2, 255], Pixel(rgba, 4, 0, 2));
    }

    [Fact]
    public void PixelIndexBitsPickTheModifierSign()
    {
        byte[] block = [0x80, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00];
        byte[] rgba = EtcDecoder.Etc1ToRgba(4, 4, block).Value!;

        Assert.Equal([134, 0, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([138, 2, 2, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([138, 2, 2, 255], Pixel(rgba, 4, 0, 1));
        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void DifferentialBlockAddsA3BitSignedDeltaToTheSecondBase()
    {
        byte[] block = [0x80, 0x01, 0x00, 0x02, 0, 0, 0, 0];
        byte[] rgba = EtcDecoder.Etc1ToRgba(4, 4, block).Value!;

        Assert.Equal([134, 2, 2, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([134, 10, 2, 255], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void PartialBlocksAreCropped()
    {
        byte[] block = [0x0F, 0x00, 0x00, 0x00, 0, 0, 0, 0];
        byte[] rgba = EtcDecoder.Etc1ToRgba(3, 2, block).Value!;

        Assert.Equal(3 * 2 * 4, rgba.Length);
        Assert.Equal([255, 2, 2, 255], Pixel(rgba, 3, 2, 1));
        Assert.Equal([2, 2, 2, 255], Pixel(rgba, 3, 1, 1));
    }

    [Fact]
    public void ShortBlockDataIsRefused() =>
        Assert.Equal("texture data is shorter than its size", EtcDecoder.Etc1ToRgba(4, 4, new byte[7]).Error);
}
