using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureChannelsTests
{
    private static readonly byte[] Two = [10, 20, 30, 40, 50, 60, 70, 80];

    [Fact]
    public void ColorKeepsEveryChannel()
    {
        Assert.Equal(Two, TextureChannels.Select(Two, TextureChannel.Color));
    }

    [Fact]
    public void RedShowsTheRedValueAsGray()
    {
        Assert.Equal([10, 10, 10, 255, 50, 50, 50, 255], TextureChannels.Select(Two, TextureChannel.Red));
    }

    [Fact]
    public void GreenShowsTheGreenValueAsGray()
    {
        Assert.Equal([20, 20, 20, 255, 60, 60, 60, 255], TextureChannels.Select(Two, TextureChannel.Green));
    }

    [Fact]
    public void BlueShowsTheBlueValueAsGray()
    {
        Assert.Equal([30, 30, 30, 255, 70, 70, 70, 255], TextureChannels.Select(Two, TextureChannel.Blue));
    }

    [Fact]
    public void AlphaShowsTheAlphaValueAsGray()
    {
        Assert.Equal([40, 40, 40, 255, 80, 80, 80, 255], TextureChannels.Select(Two, TextureChannel.Alpha));
    }

    [Fact]
    public void ToBgraSwapsRedAndBlueOnly()
    {
        Assert.Equal([30, 20, 10, 40, 70, 60, 50, 80], TextureChannels.ToBgra(Two));
    }

    [Fact]
    public void ToBgraLeavesTheSourceUnchanged()
    {
        byte[] source = [1, 2, 3, 4];
        TextureChannels.ToBgra(source);
        Assert.Equal([1, 2, 3, 4], source);
    }
}
