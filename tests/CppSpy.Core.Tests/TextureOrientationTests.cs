using System.Buffers.Binary;
using System.IO.Compression;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class TextureOrientationTests
{
    [Fact]
    public void FlipRowsReversesTheRowOrderOfAnAsymmetricImage()
    {
        byte[] rgba = [1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 6, 6, 6, 6];
        TextureImage.FlipRows(rgba, 1, 6);

        Assert.Equal([6, 6, 6, 6, 5, 5, 5, 5, 4, 4, 4, 4, 3, 3, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1], rgba);
    }

    [Fact]
    public void FlipRowsLeavesAnOddCentreRowInPlace()
    {
        byte[] rgba = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];
        TextureImage.FlipRows(rgba, 1, 3);

        Assert.Equal([9, 10, 11, 12, 5, 6, 7, 8, 1, 2, 3, 4], rgba);
    }

    [Fact]
    public void ExportedPngIsTheRightWayUp()
    {
        var payload = new Writer().Prefixed("tex").I32(0).Byte(0).Byte(0).Pad4()
            .I32(1).I32(2).I32(8).I32(0).I32(4).I32(1).Byte(1).Byte(0).Byte(0).Byte(0).Pad4()
            .I32(0).I32(1).I32(2)
            .I32(1).I32(0).I32(0).I32(1).I32(1).I32(1)
            .I32(0).I32(1).I32(0).I32(8).Raw([1, 2, 3, 4, 5, 6, 7, 8]).ToArray();
        var catalog = AssetCatalog.Load([("level0", BuildSerialized(17, [(28, false)], [(7, 0, payload)]))]);

        var png = TextureExporter.Png(catalog.Rows[0]);

        Assert.True(png.IsOk, png.Error);
        Assert.Equal([0, 5, 6, 7, 8, 0, 1, 2, 3, 4], Inflate(png.Value!));
    }

    private static byte[] Inflate(byte[] png)
    {
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(33, 4));
        using var input = new MemoryStream(png, 41, length);
        using var inflater = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflater.CopyTo(output);
        return output.ToArray();
    }
}
