using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class NormalMapsTests
{
    private static byte[] Repeat(byte[] pixel, int count)
    {
        var all = new List<byte>();
        for (int i = 0; i < count; i++) all.AddRange(pixel);
        return all.ToArray();
    }

    [Fact]
    public void FlatNormalPointingOutIsRedGreen()
    {
        Assert.Equal(NormalLayout.RedGreen, NormalMaps.Detect(Repeat([128, 128, 255, 255], 16)));
    }

    [Fact]
    public void XInAlphaAndYInGreenIsAlphaGreen()
    {
        Assert.Equal(NormalLayout.AlphaGreen, NormalMaps.Detect(Repeat([255, 255, 0, 128], 16)));
    }

    [Fact]
    public void ColoursOutsideTheUnitCircleAreNotNormals()
    {
        Assert.Equal(NormalLayout.None, NormalMaps.Detect(Repeat([0, 0, 0, 0], 16)));
    }

    [Fact]
    public void EmptyImageIsNotANormalMap()
    {
        Assert.Equal(NormalLayout.None, NormalMaps.Detect([]));
    }

    [Fact]
    public void RebuildsBlueFromRedAndGreen()
    {
        var output = NormalMaps.Rebuild([128, 128, 0, 0], NormalLayout.RedGreen);
        Assert.Equal([128, 128, 255, 255], output);
    }

    [Fact]
    public void RebuildGivesZeroBlueAtTheEdgeOfTheCircle()
    {
        var output = NormalMaps.Rebuild([255, 128, 0, 0], NormalLayout.RedGreen);
        Assert.Equal([255, 128, 128, 255], output);
    }

    [Fact]
    public void RebuildReadsXFromAlphaWhenAlphaGreen()
    {
        var output = NormalMaps.Rebuild([10, 128, 0, 255], NormalLayout.AlphaGreen);
        Assert.Equal([255, 128, 128, 255], output);
    }

    [Fact]
    public void OpaqueKeepsColourAndSetsAlphaToOne()
    {
        Assert.Equal([1, 2, 3, 255, 4, 5, 6, 255], NormalMaps.Opaque([1, 2, 3, 0, 4, 5, 6, 9]));
    }
}
