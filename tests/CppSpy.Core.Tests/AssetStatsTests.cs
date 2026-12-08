using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AssetStatsTests
{
    [Theory]
    [InlineData(0, "PCM")]
    [InlineData(1, "Vorbis")]
    [InlineData(3, "MP3")]
    [InlineData(9, "ATRAC9")]
    [InlineData(10, "codec 10")]
    [InlineData(-1, "codec -1")]
    public void CodecNamesFollowTheUnityEnum(int compression, string expected) =>
        Assert.Equal(expected, AssetStats.CodecName(compression));

    [Fact]
    public void TrianglesAreIndexCountOverThree()
    {
        var mesh = new MeshReader.MeshData("m", 4, new float[12], null, null, [0u, 1u, 2u, 2u, 3u, 1u], 0);

        var model = AssetStats.ModelOf(mesh);

        Assert.Equal(4, model.Vertices);
        Assert.Equal(2, model.Triangles);
    }
}
