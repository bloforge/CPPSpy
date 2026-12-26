using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class ThumbnailDecoderTests
{
    private const int Dxt1 = 10;
    private const int Rgba32 = 4;
    private const int Rg16 = 62;
    private const int AstcRgba6x6 = 56;
    private const int AstcHdr8x8 = 69;
    private const int Pvrtc4 = 32;
    private const int Dxt1Crunched = 28;

    [Fact]
    public void BlockMipOffsetsCountFourByFourBlocks()
    {
        Assert.True(TextureMips.TryRange(Dxt1, 4096, 4096, 0, out long offset0, out long size0));
        Assert.Equal(0, offset0);
        Assert.Equal(8388608, size0);

        Assert.True(TextureMips.TryRange(Dxt1, 4096, 4096, 2, out long offset2, out long size2));
        Assert.Equal(10485760, offset2);
        Assert.Equal(524288, size2);
    }

    [Fact]
    public void UncompressedMipOffsetsCountPixels()
    {
        Assert.True(TextureMips.TryRange(Rgba32, 256, 256, 3, out long offset, out long size));
        Assert.Equal(344064, offset);
        Assert.Equal(4096, size);
    }

    [Fact]
    public void NonSquareMipsKeepTheirShape()
    {
        Assert.True(TextureMips.TryRange(Rgba32, 4, 2, 2, out long offset, out long size));
        Assert.Equal(40, offset);
        Assert.Equal(4, size);
    }

    [Fact]
    public void AstcBlocksAreSixBySix()
    {
        Assert.True(TextureMips.TryRange(AstcRgba6x6, 13, 13, 0, out _, out long size));
        Assert.Equal(144, size);
    }

    [Fact]
    public void AstcHdrBlocksAreSlicedLikeOtherAstcBlocks()
    {
        Assert.True(TextureMips.TryRange(AstcHdr8x8, 16, 16, 1, out long offset, out long size));
        Assert.Equal(64, offset);
        Assert.Equal(16, size);
    }

    [Fact]
    public void TwoByteFormatUsesTwoBytesPerPixel()
    {
        Assert.True(TextureMips.TryRange(Rg16, 10, 10, 0, out _, out long size));
        Assert.Equal(200, size);
    }

    [Theory]
    [InlineData(Pvrtc4)]
    [InlineData(Dxt1Crunched)]
    public void UnknownLayoutsRefuseToSliceMips(int format) =>
        Assert.False(TextureMips.TryRange(format, 256, 256, 1, out _, out _));

    [Theory]
    [InlineData(4096, 4096, 13, 128, 5)]
    [InlineData(4096, 4096, 3, 128, 2)]
    [InlineData(4096, 4096, 13, 5000, 0)]
    [InlineData(4096, 1024, 13, 128, 5)]
    [InlineData(100, 100, 1, 4, 0)]
    [InlineData(4096, 4096, 0, 128, 0)]
    public void SmallestMipAtLeastTheSideIsChosen(int width, int height, int mipCount, int side, int expected) =>
        Assert.Equal(expected, TextureMips.LevelFor(width, height, mipCount, side));
}
