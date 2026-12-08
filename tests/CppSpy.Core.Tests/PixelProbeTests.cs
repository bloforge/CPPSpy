using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class PixelProbeTests
{
    [Fact]
    public void IndexCountsRowsOfFourBytes()
    {
        Assert.Equal(0, PixelProbe.Index(3, 2, 0, 0));
        Assert.Equal(4, PixelProbe.Index(3, 2, 1, 0));
        Assert.Equal(12, PixelProbe.Index(3, 2, 0, 1));
        Assert.Equal(20, PixelProbe.Index(3, 2, 2, 1));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(3, 0)]
    [InlineData(0, 2)]
    public void IndexRejectsPointsOutsideTheImage(int x, int y)
    {
        Assert.Null(PixelProbe.Index(3, 2, x, y));
    }

    [Fact]
    public void IndexRejectsEmptyImages()
    {
        Assert.Null(PixelProbe.Index(0, 2, 0, 0));
    }

    [Fact]
    public void HexWritesRedGreenBlueAlphaInUpperCase()
    {
        byte[] rgba = [0x0a, 0xbc, 0xff, 0x00, 1, 2, 3, 4];
        Assert.Equal("#0ABCFF00", PixelProbe.Hex(rgba, 0));
        Assert.Equal("#01020304", PixelProbe.Hex(rgba, 4));
    }
}
