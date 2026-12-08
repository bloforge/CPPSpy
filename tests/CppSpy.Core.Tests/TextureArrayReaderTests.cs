using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureArrayReaderTests
{
    private static byte[] Object(int format, int width, int height, int depth, int imageSize)
    {
        var bytes = new List<byte>();
        void Int(int value) => bytes.AddRange(BitConverter.GetBytes(value));
        Int(0);
        Int(0);
        bytes.Add(0);
        bytes.Add(0);
        bytes.AddRange([0, 0]);
        Int(0);
        Int(format);
        Int(width);
        Int(height);
        Int(depth);
        Int(1);
        Int(width * height * depth * 4);
        for (int i = 0; i < 24; i++) bytes.Add(0);
        Int(0);
        bytes.Add(1);
        bytes.AddRange([0, 0, 0]);
        Int(imageSize);
        for (int i = 0; i < width * height * depth * 4; i++) bytes.Add((byte)i);
        return bytes.ToArray();
    }

    [Fact]
    public void Texture3DReadsTheVolumeAndItsPixelsFromTheTypeTreeLayout()
    {
        var result = TextureReader.ReadArray(Object(4, 2, 2, 2, 32), "2021.3.45f2", false, "Texture3D");

        Assert.True(result.IsOk);
        Assert.True(result.Value!.Volume);
        Assert.Equal(2, result.Value!.Depth);
        Assert.Equal(1, result.Value!.ImageCount);
        Assert.Equal(76, result.Value!.DataOffset);
        Assert.Equal(32, result.Value!.DataSize);
    }

    [Fact]
    public void ArrayDataThatDoesNotMatchItsFormatIsRefused()
    {
        var result = TextureReader.ReadArray(Object(4, 2, 2, 2, 16), "2021.3.45f2", false, "Texture3D");

        Assert.False(result.IsOk);
        Assert.Equal("Texture3D data is 16 bytes, not the 32 that format 4 needs", result.Error);
    }

    [Fact]
    public void Texture2DArrayCountsItsSlicesAsLayers()
    {
        var result = TextureReader.ReadArray(Object(4, 2, 2, 3, 48), "2021.3.45f2", false, "Texture2DArray");

        Assert.True(result.IsOk);
        Assert.False(result.Value!.Volume);
        Assert.Equal(3, result.Value!.ImageCount);
    }
}
