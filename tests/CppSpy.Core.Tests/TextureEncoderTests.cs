using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class TextureEncoderTests
{
    private const string Version = "2020.3.0f1";

    private static byte[] Texture(int width, int height, int format, byte[] data)
    {
        var writer = new Writer()
            .I32(1).Byte(0x74).Zeros(3).I32(0).Byte(0).Byte(0).Pad4()
            .I32(width).I32(height).I32(width * height * 4).I32(0).I32(format).I32(1)
            .Byte(0).Byte(0).Byte(0).Byte(0)
            .I32(0).I32(1).I32(0).Zeros(24).I32(0).I32(0)
            .I32(0)
            .I32(data.Length).Raw(data).Zeros(16);
        return writer.ToArray();
    }

    private static AssetRow Row(byte[] payload) =>
        AssetCatalog.Load([("level0", BuildSerialized(17, [(28, false)], [(1, 0, payload)]))]).Rows.Single();

    private static readonly byte[] Pixels =
    [
        1, 2, 3, 4, 5, 6, 7, 8,
        9, 10, 11, 12, 13, 14, 15, 16,
        17, 18, 19, 20, 21, 22, 23, 24,
    ];

    [Fact]
    public void EncodedTextureReadsBackWithTheNewSizeAndRgba32()
    {
        var row = Row(Texture(1, 1, 3, [0, 0, 0, 0]));

        var encoded = TextureEncoder.EncodeRgba32(row, 2, 3, Pixels);

        Assert.True(encoded.IsOk, encoded.Error);
        var read = TextureReader.Read(encoded.Value!, Version, bigEndian: true);
        Assert.True(read.IsOk, read.Error);
        Assert.Equal(2, read.Value!.Width);
        Assert.Equal(3, read.Value.Height);
        Assert.Equal(4, read.Value.Format);
        Assert.Equal(1, read.Value.MipCount);
        Assert.Equal(24, read.Value.DataSize);
        Assert.Equal(96, read.Value.DataOffset);
        Assert.False(read.Value.IsStreamed);
    }

    [Fact]
    public void PixelsDecodeBackToTheSameImage()
    {
        var row = Row(Texture(1, 1, 3, [0, 0, 0, 0]));
        var encoded = TextureEncoder.EncodeRgba32(row, 2, 3, Pixels).Value!;
        var texture = TextureReader.Read(encoded, Version, bigEndian: true).Value!;

        var decoded = TextureDecoder.ToRgba(texture, encoded.AsSpan(texture.DataOffset, texture.DataSize));

        Assert.True(decoded.IsOk, decoded.Error);
        TextureImage.FlipRows(decoded.Value!, texture.Width, texture.Height);
        Assert.Equal(Pixels, decoded.Value);
    }

    [Fact]
    public void RowsAreStoredBottomUpAndTheObjectEndsWithEmptyStreamFields()
    {
        var row = Row(Texture(1, 1, 3, [0, 0, 0, 0]));

        var encoded = TextureEncoder.EncodeRgba32(row, 2, 3, Pixels).Value!;

        Assert.Equal(Pixels[16..24], encoded[96..104]);
        Assert.Equal(Pixels[0..8], encoded[112..120]);
        Assert.Equal(136, encoded.Length);
        Assert.Equal(new byte[16], encoded[120..136]);
    }

    [Fact]
    public void PixelCountMustMatchTheSize()
    {
        var row = Row(Texture(1, 1, 3, [0, 0, 0, 0]));

        var encoded = TextureEncoder.EncodeRgba32(row, 2, 3, Pixels.AsSpan(0, 23));

        Assert.False(encoded.IsOk);
    }

    [Fact]
    public void SizeZeroIsRefused()
    {
        var row = Row(Texture(1, 1, 3, [0, 0, 0, 0]));

        Assert.False(TextureEncoder.EncodeRgba32(row, 0, 3, []).IsOk);
    }
}
