using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class Bc6hDecoderTests
{
    private static readonly byte[] UnsignedMaxRed = [0x3, 0x0, 0x0, 0x0, 0xf8, 0x1f, 0x0, 0x0, 0xf0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0];
    private static readonly byte[] SignedNegativeRed = [0x3, 0x0, 0x0, 0x0, 0xf8, 0x1f, 0x0, 0x0, 0xf0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0];
    private static readonly byte[] SignedPositiveRed = [0x3, 0x0, 0x0, 0x0, 0xf8, 0x7, 0x0, 0x0, 0xf0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0];

    private static byte[] Pixel(byte[] rgba, int width, int x, int y)
    {
        int start = (y * width + x) * 4;
        return rgba[start..(start + 4)];
    }

    [Fact]
    public void UnsignedFullEndpointIsFullBrightAndZeroEndpointIsBlack()
    {
        byte[] rgba = Bc6hDecoder.Unsigned(4, 4, UnsignedMaxRed).Value!;

        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 0, 0));
        Assert.Equal([255, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void SignedNegativeEndpointClampsToBlack()
    {
        byte[] rgba = Bc6hDecoder.Signed(4, 4, SignedNegativeRed).Value!;

        Assert.Equal([0, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void SignedPositiveEndpointIsFullBright()
    {
        byte[] rgba = Bc6hDecoder.Signed(4, 4, SignedPositiveRed).Value!;

        Assert.Equal([255, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void ExposureScalesBeforeClamping()
    {
        byte[] rgba = Bc6hDecoder.Signed(4, 4, SignedPositiveRed, 0.5f).Value!;

        Assert.Equal([187, 0, 0, 255], Pixel(rgba, 4, 1, 0));
    }

    [Fact]
    public void ShortDataFails()
    {
        var result = Bc6hDecoder.Unsigned(4, 4, new byte[15]);

        Assert.False(result.IsOk);
        Assert.Equal("texture data is shorter than its size", result.Error);
    }
}
