using System.Buffers.Binary;
using System.IO.Compression;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class TexturePngTests
{
    private static TextureInfo Texture(int format, int width, int height, int size) =>
        new("t", width, height, format, 1, 1, size, 0, string.Empty, 0, 0);

    internal static byte[] Inflate(byte[] zlib)
    {
        using var input = new MemoryStream(zlib);
        using var inflater = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflater.CopyTo(output);
        return output.ToArray();
    }

    internal static byte[] FirstIdatData(byte[] png)
    {
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(33, 4));
        Assert.Equal("IDAT", System.Text.Encoding.ASCII.GetString(png, 37, 4));
        return png[41..(41 + length)];
    }

    [Fact]
    public void Crc32MatchesTheCheckValue() =>
        Assert.Equal(0xCBF43926u, PngWriter.Crc32("123456789"u8));

    [Fact]
    public void EncodedPngHasTheSignatureHeaderAndTheStandardEnd()
    {
        byte[] rgba = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] png = PngWriter.Encode(2, 1, rgba).Value!;

        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        Assert.Equal([0, 0, 0, 13], png[8..12]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal([0, 0, 0, 2, 0, 0, 0, 1, 8, 6, 0, 0, 0], png[16..29]);
        Assert.Equal([0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82], png[^12..]);
    }

    [Fact]
    public void ScanlinesStartWithAFilterByteAndHoldTheRgbaRows()
    {
        byte[] png = PngWriter.Encode(2, 1, [1, 2, 3, 4, 5, 6, 7, 8]).Value!;

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], Inflate(FirstIdatData(png)));
    }

    [Fact]
    public void ZlibTrailerIsTheAdler32OfTheScanlines()
    {
        byte[] data = FirstIdatData(PngWriter.Encode(2, 1, [1, 2, 3, 4, 5, 6, 7, 8]).Value!);

        Assert.Equal([0x00, 0x81, 0x00, 0x25], data[^4..]);
    }

    [Fact]
    public void EncodeRefusesPixelsShorterThanTheSize() =>
        Assert.Equal("image size is not valid", PngWriter.Encode(0, 1, []).Error);

    [Fact]
    public void EncodeRefusesAShortPixelBuffer() =>
        Assert.False(PngWriter.Encode(2, 1, [1, 2, 3]).IsOk);

    [Fact]
    public void Rgba32IsCopiedAsIs()
    {
        byte[] rgba = TextureDecoder.ToRgba(Texture(4, 2, 1, 8), [1, 2, 3, 4, 5, 6, 7, 8]).Value!;

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], rgba);
    }

    [Fact]
    public void Argb32MovesAlphaFromTheFirstByte() =>
        Assert.Equal([0x10, 0x20, 0x30, 0x80], TextureDecoder.ToRgba(Texture(5, 1, 1, 4), [0x80, 0x10, 0x20, 0x30]).Value!);

    [Fact]
    public void Bgra32SwapsRedAndBlue() =>
        Assert.Equal([0x10, 0x20, 0x30, 0xFF], TextureDecoder.ToRgba(Texture(14, 1, 1, 4), [0x30, 0x20, 0x10, 0xFF]).Value!);

    [Fact]
    public void Rgb24GetsFullAlpha() =>
        Assert.Equal([0xAA, 0xBB, 0xCC, 0xFF], TextureDecoder.ToRgba(Texture(3, 1, 1, 3), [0xAA, 0xBB, 0xCC]).Value!);

    [Fact]
    public void R8IsGreyWithFullAlpha() =>
        Assert.Equal([0x40, 0x40, 0x40, 0xFF], TextureDecoder.ToRgba(Texture(63, 1, 1, 1), [0x40]).Value!);

    [Fact]
    public void Alpha8IsWhiteWithTheValueAsAlpha() =>
        Assert.Equal([0xFF, 0xFF, 0xFF, 0x7F], TextureDecoder.ToRgba(Texture(1, 1, 1, 1), [0x7F]).Value!);

    [Fact]
    public void ShortPixelDataIsRefused() =>
        Assert.Equal("texture data is shorter than its size", TextureDecoder.ToRgba(Texture(4, 2, 2, 8), new byte[8]).Error);

    [Fact]
    public void UnsupportedFormatsSayWhichFormatItIs() =>
        Assert.Equal("PVRTC_RGB2 textures cannot be decoded yet", TextureDecoder.ToRgba(Texture(30, 8, 8, 8), new byte[8]).Error);

    [Fact]
    public void ExportWritesAPngNamedAfterTheObject()
    {
        var payload = new Writer().Prefixed("tex").I32(0).Byte(0).Byte(0).Pad4()
            .I32(2).I32(1).I32(8).I32(0).I32(4).I32(1).Byte(1).Byte(0).Byte(0).Byte(0).Pad4()
            .I32(0).I32(1).I32(2)
            .I32(1).I32(0).I32(0).I32(1).I32(1).I32(1)
            .I32(0).I32(1).I32(0).I32(8).Raw([1, 2, 3, 4, 5, 6, 7, 8]).ToArray();
        byte[] file = BuildSerialized(17, [(28, false)], [(7, 0, payload)]);
        var catalog = AssetCatalog.Load([("level0", file)]);
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-texture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var row = catalog.Rows.Single();
            var result = AssetExporter.ExportConverted([row], folder, catalog.Streams);

            Assert.True(result.IsOk, result.Error);
            Assert.Equal(1, result.Value);
            var png = File.ReadAllBytes(Path.Combine(folder, "tex_7.png"));
            Assert.Equal(0x89, png[0]);
            Assert.Equal(new byte[] { 0, 0, 0, 2, 0, 0, 0, 1 }, png[16..24]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    internal static byte[] StreamedTextureFile() =>
        BuildSerialized(17, [(28, false)], [(7, 0, new Writer().Prefixed("tex").I32(0).Byte(0).Byte(0).Pad4()
            .I32(2).I32(1).I32(8).I32(0).I32(4).I32(1).Byte(1).Byte(0).Byte(0).Byte(0).Pad4()
            .I32(0).I32(1).I32(2)
            .I32(1).I32(0).I32(0).I32(1).I32(1).I32(1)
            .I32(0).I32(1).I32(0).I32(0).I64(4).U32(8).Prefixed("archive:/CAB-1/CAB-1.resS").ToArray())]);

    [Fact]
    public void StreamedTexturePixelsComeFromTheResFile()
    {
        byte[] resS = [9, 9, 9, 9, 1, 2, 3, 4, 5, 6, 7, 8, 9, 9, 9, 9];
        var catalog = AssetCatalog.Load([("level0", StreamedTextureFile()), ("CAB-1.resS", resS)]);

        Assert.Single(catalog.Rows);
        Assert.True(catalog.Streams.ContainsKey("CAB-1.resS"));
        var png = TextureExporter.Png(catalog.Rows[0], catalog.Streams);

        Assert.True(png.IsOk, png.Error);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], Inflate(FirstIdatData(png.Value!)));
    }

    [Fact]
    public void StreamedTextureNamesTheMissingResFile()
    {
        var catalog = AssetCatalog.Load([("level0", StreamedTextureFile())]);

        Assert.Equal("texture pixels are in CAB-1.resS, which is not loaded", TextureExporter.Png(catalog.Rows[0], catalog.Streams).Error);
    }

    [Fact]
    public void StreamedTextureRefusesAResFileThatIsTooShort()
    {
        var catalog = AssetCatalog.Load([("level0", StreamedTextureFile()), ("CAB-1.resS", [9, 9, 9])]);

        Assert.Equal("CAB-1.resS is shorter than the texture data", TextureExporter.Png(catalog.Rows[0], catalog.Streams).Error);
    }
}
