using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureThumbnailTests
{
    [Fact]
    public void SmallTextureIsNotResized()
    {
        var source = new DecodedTexture(2, 2, new byte[16]);

        var fitted = TextureThumbnail.Fit(source, 4);

        Assert.Same(source, fitted);
    }

    [Fact]
    public void FourPixelsAverageToOne()
    {
        byte[] rgba =
        [
            0, 0, 0, 255,
            0, 0, 0, 255,
            100, 200, 50, 255,
            100, 200, 50, 255,
        ];

        var fitted = TextureThumbnail.Fit(new DecodedTexture(2, 2, rgba), 1);

        Assert.Equal(1, fitted.Width);
        Assert.Equal(1, fitted.Height);
        Assert.Equal(new byte[] { 50, 100, 25, 255 }, fitted.Rgba);
    }

    [Fact]
    public void AspectRatioIsKept()
    {
        var source = new DecodedTexture(8, 4, new byte[8 * 4 * 4]);

        var fitted = TextureThumbnail.Fit(source, 4);

        Assert.Equal(4, fitted.Width);
        Assert.Equal(2, fitted.Height);
        Assert.Equal(4 * 2 * 4, fitted.Rgba.Length);
    }

    [Fact]
    public void ThinTextureNeverDropsBelowOnePixel()
    {
        var source = new DecodedTexture(1000, 1, new byte[1000 * 4]);

        var fitted = TextureThumbnail.Fit(source, 10);

        Assert.Equal(10, fitted.Width);
        Assert.Equal(1, fitted.Height);
    }

    [Fact]
    public void BgraSwapsRedAndBlueOnly()
    {
        var texture = new DecodedTexture(1, 1, [10, 20, 30, 255]);

        Assert.Equal(new byte[] { 30, 20, 10, 255 }, TextureThumbnail.Bgra(texture));
    }
}
