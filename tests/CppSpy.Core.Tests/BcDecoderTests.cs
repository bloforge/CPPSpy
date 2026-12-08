using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class BcDecoderTests
{
    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void Bc4UsesTheEightLevelTableWhenFirstEndpointIsLarger()
    {
        byte[] block = [255, 0, 0xD0, 0x01, 0, 0, 0, 0];
        byte[] rgba = BcDecoder.Bc4(4, 4, block).Value!;

        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([218, 218, 218, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([36, 36, 36, 255], Pixel(rgba, 4, 2, 0));
        Assert.Equal([255, 255, 255, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void Bc4UsesTheSixLevelTableWithZeroAndFullRangeWhenFirstEndpointIsSmaller()
    {
        byte[] block = [0, 255, 0xD0, 0x00, 0, 0, 0, 0];
        byte[] rgba = BcDecoder.Bc4(4, 4, block).Value!;

        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([51, 51, 51, 255], Pixel(rgba, 4, 1, 0));
        Assert.Equal([102, 102, 102, 255], Pixel(rgba, 4, 2, 0));
    }

    [Fact]
    public void Bc5PutsTheFirstBlockInRedAndTheSecondInGreen()
    {
        byte[] block = [255, 0, 0, 0, 0, 0, 0, 0, 128, 128, 0, 0, 0, 0, 0, 0];
        byte[] rgba = BcDecoder.Bc5(4, 4, block).Value!;

        Assert.Equal([255, 128, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([255, 128, 0, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void EacUnsignedUsesMultiplierAndTableIndexInColumnOrder()
    {
        byte[] block = [100, 0x10, 0, 0, 0, 0, 0, 0x07];
        byte[] rgba = BcDecoder.EacR(4, 4, block).Value!;

        Assert.Equal([97, 97, 97, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([114, 114, 114, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void EacSignedCentresTheRangeOnZero()
    {
        byte[] block = [0xEC, 0x00, 0, 0, 0, 0, 0, 0];
        byte[] rgba = BcDecoder.EacRSigned(4, 4, block).Value!;

        Assert.Equal([107, 107, 107, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([107, 107, 107, 255], Pixel(rgba, 4, 3, 3));
    }

    [Fact]
    public void EacRgReadsTwoBlocksAsRedAndGreen()
    {
        byte[] block = [100, 0, 0, 0, 0, 0, 0, 0, 50, 0, 0, 0, 0, 0, 0, 0];
        byte[] rgba = BcDecoder.EacRg(4, 4, block).Value!;

        Assert.Equal([100, 50, 0, 255], Pixel(rgba, 4, 0, 0));
    }

    [Fact]
    public void PartialBlocksAreCroppedToTheTextureSize()
    {
        byte[] block = new byte[16];
        block[0] = block[1] = block[8] = block[9] = 200;
        byte[] rgba = BcDecoder.Bc4(5, 3, block).Value!;

        Assert.Equal(5 * 3 * 4, rgba.Length);
        Assert.Equal([200, 200, 200, 255], Pixel(rgba, 5, 4, 2));
    }

    [Fact]
    public void ShortDataFails()
    {
        var result = BcDecoder.Bc5(4, 4, new byte[15]);

        Assert.False(result.IsOk);
        Assert.Equal("texture data is shorter than its size", result.Error);
    }
}
