using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class SpriteImageTests
{
    [Fact]
    public void CutsTheRectFromTheBottomLeftOrigin()
    {
        var texture = Grid(4, 4);
        var sprite = Sprite((2, 0, 2, 2), (2, 0, 2, 2), 0);

        var cut = SpriteImage.Cut(sprite, texture);

        Assert.True(cut.IsOk, cut.Error);
        Assert.Equal(2, cut.Value!.Width);
        Assert.Equal(2, cut.Value!.Height);
        Assert.Equal(new byte[] { 2, 2, 0, 255, 3, 2, 0, 255, 2, 3, 0, 255, 3, 3, 0, 255 }, cut.Value!.Rgba);
    }

    [Fact]
    public void PlacesTrimmedContentAtItsOffsetInsideTheRect()
    {
        var texture = Grid(4, 4);
        var sprite = Sprite((0, 0, 4, 4), (1, 1, 2, 2), 0);

        var cut = SpriteImage.Cut(sprite, texture);

        Assert.True(cut.IsOk, cut.Error);
        var pixels = cut.Value!.Rgba;
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, pixels[..4]);
        Assert.Equal(new byte[] { 1, 1, 0, 255 }, Pixel(pixels, 4, 1, 1));
        Assert.Equal(new byte[] { 2, 2, 0, 255 }, Pixel(pixels, 4, 2, 2));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, Pixel(pixels, 4, 3, 3));
    }

    [Fact]
    public void RefusesARectOutsideItsTexture()
    {
        var cut = SpriteImage.Cut(Sprite((3, 0, 2, 2), (3, 0, 2, 2), 0), Grid(4, 4));

        Assert.False(cut.IsOk);
        Assert.Contains("outside", cut.Error);
    }

    [Fact]
    public void RefusesANonFiniteRect()
    {
        var cut = SpriteImage.Cut(Sprite((float.NaN, 0, 2, 2), (0, 0, 2, 2), 0), Grid(4, 4));

        Assert.False(cut.IsOk);
    }

    [Fact]
    public void FlipHorizontalReversesEachRow()
    {
        var texture = new DecodedTexture(2, 1, [1, 0, 0, 255, 2, 0, 0, 255]);
        var cut = SpriteImage.Cut(Sprite((0, 0, 2, 1), (0, 0, 2, 1), SpriteInfo.FlipHorizontal), texture);

        Assert.True(cut.IsOk, cut.Error);
        Assert.Equal(new byte[] { 2, 0, 0, 255, 1, 0, 0, 255 }, cut.Value!.Rgba);
    }

    [Fact]
    public void OrientedRotatesARegionCounterClockwiseForRotate90()
    {
        byte[] pixels = [1, 0, 0, 255, 2, 0, 0, 255];

        var result = SpriteImage.Oriented(pixels, 2, 1, SpriteInfo.Rotate90);

        Assert.Equal(new byte[] { 2, 0, 0, 255, 1, 0, 0, 255 }, result);
    }

    [Fact]
    public void OrientedReversesAThreePixelRowForRotate180()
    {
        byte[] pixels = [1, 0, 0, 255, 2, 0, 0, 255, 3, 0, 0, 255];

        var result = SpriteImage.Oriented(pixels, 3, 1, SpriteInfo.Rotate180);

        Assert.Equal(new byte[] { 3, 0, 0, 255, 2, 0, 0, 255, 1, 0, 0, 255 }, result);
    }

    [Fact]
    public void OrientedFlipsRowsForFlipVertical()
    {
        byte[] pixels = [1, 0, 0, 255, 2, 0, 0, 255];

        var result = SpriteImage.Oriented(pixels, 1, 2, SpriteInfo.FlipVertical);

        Assert.Equal(new byte[] { 2, 0, 0, 255, 1, 0, 0, 255 }, result);
    }

    [Fact]
    public void ReadsThePackingRotationFromSettings()
    {
        var sprite = Sprite((0, 0, 1, 1), (0, 0, 1, 1), SpriteInfo.Rotate90);

        Assert.Equal(SpriteInfo.Rotate90, sprite.PackingRotation);
        Assert.False(sprite.IsTightMesh);
    }

    private static SpriteInfo Sprite((float X, float Y, float Width, float Height) rect, (float X, float Y, float Width, float Height) textureRect, int rotation) =>
        new("test", rect, textureRect, 100, (0.5f, 0.5f), (uint)(rotation << 2), new ObjectPointer(0, 1), []);

    private static DecodedTexture Grid(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = (y * width + x) * 4;
                rgba[at] = (byte)x;
                rgba[at + 1] = (byte)y;
                rgba[at + 3] = 255;
            }
        }
        return new DecodedTexture(width, height, rgba);
    }

    private static byte[] Pixel(byte[] rgba, int width, int x, int y) => rgba.AsSpan((y * width + x) * 4, 4).ToArray();
}
