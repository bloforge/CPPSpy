using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureStreamRangeTests
{
    [Fact]
    public void StreamedPixelsAreReadAsOneRangeOfTheResFile()
    {
        byte[] resS = [9, 9, 9, 9, 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 9, 9];
        var requests = new List<(long Offset, int Count)>();
        var source = new StreamSource("CAB-1.resS", resS.Length, (offset, count) =>
        {
            requests.Add((offset, count));
            return Result<byte[]>.Ok(resS.AsSpan((int)offset, count).ToArray());
        });
        var catalog = AssetCatalog.Load([("level0", TexturePngTests.StreamedTextureFile())], [source]);

        var png = TextureExporter.Png(catalog.Rows[0], catalog.Streams);

        Assert.True(png.IsOk, png.Error);
        Assert.Equal([(4L, 8)], requests);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], TexturePngTests.Inflate(TexturePngTests.FirstIdatData(png.Value!)));
    }

    [Fact]
    public void ReadFailureFromTheSourceIsReported()
    {
        var source = new StreamSource("CAB-1.resS", 16, (_, _) => Result<byte[]>.Fail("cannot read CAB-1.resS: disk error"));
        var catalog = AssetCatalog.Load([("level0", TexturePngTests.StreamedTextureFile())], [source]);

        Assert.Equal("cannot read CAB-1.resS: disk error", TextureExporter.Png(catalog.Rows[0], catalog.Streams).Error);
    }

    [Fact]
    public void RangePastTheEndOfTheResFileIsRefusedWithoutReading()
    {
        int reads = 0;
        var source = new StreamSource("CAB-1.resS", 6, (_, _) =>
        {
            reads++;
            return Result<byte[]>.Ok([]);
        });
        var catalog = AssetCatalog.Load([("level0", TexturePngTests.StreamedTextureFile())], [source]);

        Assert.Equal("CAB-1.resS is shorter than the texture data", TextureExporter.Png(catalog.Rows[0], catalog.Streams).Error);
        Assert.Equal(0, reads);
    }
}
