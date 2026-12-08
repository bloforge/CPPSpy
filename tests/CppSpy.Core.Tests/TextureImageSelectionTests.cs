using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureImageSelectionTests
{
    [Fact]
    public void EtcMipChainAddsEveryLevelOfEightByteBlocks()
    {
        var texture = new TextureInfo("chain", 128, 128, 34, 8, 1, 10936, 0, string.Empty, 0, 0);

        Assert.Equal(10936, TextureImage.ChainBytes(texture));
    }

    [Fact]
    public void RgbaMipChainAddsFourBytesPerPixel()
    {
        var texture = new TextureInfo("chain", 2, 2, 4, 2, 1, 20, 0, string.Empty, 0, 0);

        Assert.Equal(20, TextureImage.ChainBytes(texture));
    }

    [Fact]
    public void ChainIsUnknownForFormatsWithoutAByteSize()
    {
        var texture = new TextureInfo("pvrtc", 8, 8, 30, 1, 1, 32, 0, string.Empty, 0, 0);

        Assert.Null(TextureImage.ChainBytes(texture));
    }

    [Fact]
    public void SelectsTheMipOfAGivenFaceAfterTheEarlierFaces()
    {
        var texture = new TextureInfo("cube", 8, 8, 34, 2, 6, 240, 0, string.Empty, 0, 0);
        var selected = TextureImage.SelectImage(texture, 2, 1);

        Assert.True(selected.IsOk);
        Assert.Equal(112, selected.Value!.Offset);
        Assert.Equal(8, selected.Value!.Length);
        Assert.Equal(4, selected.Value!.Texture.Width);
        Assert.Equal(4, selected.Value!.Texture.Height);
    }

    [Fact]
    public void TopMipOfTheFirstFaceStartsAtTheDataOffset()
    {
        var texture = new TextureInfo("cube", 8, 8, 34, 2, 6, 240, 0, string.Empty, 0, 0);
        var selected = TextureImage.SelectImage(texture, 0, 0);

        Assert.Equal(0, selected.Value!.Offset);
        Assert.Equal(32, selected.Value!.Length);
        Assert.Equal(8, selected.Value!.Texture.Width);
    }

    [Fact]
    public void FacesOrMipsOutsideTheTextureAreRefused()
    {
        var texture = new TextureInfo("cube", 8, 8, 34, 2, 6, 240, 0, string.Empty, 0, 0);

        Assert.Equal("layer 6 is not in the texture", TextureImage.SelectImage(texture, 6, 0).Error);
        Assert.Equal("mip 2 is not in the texture", TextureImage.SelectImage(texture, 0, 2).Error);
    }

    [Fact]
    public void VolumeSlicesSitInsideEachMip()
    {
        var volume = new TextureInfo("volume", 4, 4, 34, 2, 1, 24, 0, string.Empty, 0, 0) { Volume = true, Depth = 2 };

        Assert.Equal(24, TextureImage.ChainBytes(volume));
        Assert.Equal(8, TextureImage.SelectImage(volume, 1, 0).Value!.Offset);
        Assert.Equal(16, TextureImage.SelectImage(volume, 0, 1).Value!.Offset);
        Assert.Equal(8, TextureImage.SelectImage(volume, 0, 1).Value!.Length);
        Assert.Equal("layer 2 is not in the texture", TextureImage.SelectImage(volume, 2, 0).Error);
    }

    [Fact]
    public void SelectionPastTheDataIsRefused()
    {
        var texture = new TextureInfo("cube", 8, 8, 34, 2, 6, 100, 0, string.Empty, 0, 0);

        Assert.Equal("texture data is shorter than its size", TextureImage.SelectImage(texture, 5, 0).Error);
    }

    [Fact]
    public void StreamedSelectionUsesTheStreamSize()
    {
        var texture = new TextureInfo("streamed", 8, 8, 34, 2, 6, 0, 0, "resources.assets.resS", 64, 240);
        var selected = TextureImage.SelectImage(texture, 1, 0);

        Assert.Equal(40, selected.Value!.Offset);
        Assert.Equal(32, selected.Value!.Length);
    }
}
