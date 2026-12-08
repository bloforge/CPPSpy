using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class CubeCrossTests
{
    private static byte[] Faces(int face) => [(byte)(10 * face), 0, 0, 255];

    private static List<byte[]> OneByOneFaces() => Enumerable.Range(0, 6).Select(Faces).ToList();

    private static byte[] PixelAt(byte[] image, int width, int x, int y)
    {
        int start = ((y * width) + x) * 4;
        return image[start..(start + 4)];
    }

    [Fact]
    public void SingleFacesLandInTheStandardCrossCells()
    {
        var result = CubeCross.Compose(OneByOneFaces(), 1);
        Assert.True(result.IsOk);
        var image = result.Value!;
        Assert.Equal(4 * 3 * 4, image.Length);
        Assert.Equal(Faces(2), PixelAt(image, 4, 1, 0));
        Assert.Equal(Faces(1), PixelAt(image, 4, 0, 1));
        Assert.Equal(Faces(4), PixelAt(image, 4, 1, 1));
        Assert.Equal(Faces(0), PixelAt(image, 4, 2, 1));
        Assert.Equal(Faces(5), PixelAt(image, 4, 3, 1));
        Assert.Equal(Faces(3), PixelAt(image, 4, 1, 2));
    }

    [Fact]
    public void EmptyCornersStayTransparent()
    {
        var image = CubeCross.Compose(OneByOneFaces(), 1).Value!;
        Assert.Equal([0, 0, 0, 0], PixelAt(image, 4, 0, 0));
        Assert.Equal([0, 0, 0, 0], PixelAt(image, 4, 3, 2));
    }

    [Fact]
    public void FacesAreCopiedRowByRow()
    {
        byte[] face0 = [1, 1, 1, 255, 2, 2, 2, 255, 3, 3, 3, 255, 4, 4, 4, 255];
        var faces = new List<byte[]> { face0 };
        for (int i = 1; i < 6; i++) faces.Add(new byte[16]);
        var image = CubeCross.Compose(faces, 2).Value!;
        int width = 8;
        Assert.Equal([1, 1, 1, 255], PixelAt(image, width, 4, 2));
        Assert.Equal([2, 2, 2, 255], PixelAt(image, width, 5, 2));
        Assert.Equal([3, 3, 3, 255], PixelAt(image, width, 4, 3));
        Assert.Equal([4, 4, 4, 255], PixelAt(image, width, 5, 3));
    }

    [Fact]
    public void RejectsFacesOfDifferentSize()
    {
        var faces = OneByOneFaces();
        faces[3] = new byte[8];
        Assert.False(CubeCross.Compose(faces, 1).IsOk);
    }

    [Fact]
    public void RejectsAWrongFaceCount()
    {
        Assert.False(CubeCross.Compose(OneByOneFaces()[..5], 1).IsOk);
    }

    [Fact]
    public void FaceNamesFollowUnityOrder()
    {
        Assert.Equal(["+x", "-x", "+y", "-y", "+z", "-z"], Enumerable.Range(0, 6).Select(CubeCross.FaceName));
    }
}
