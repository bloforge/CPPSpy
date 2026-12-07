using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureBandTests
{
    private static byte[] Random(int length)
    {
        var data = new byte[length];
        new Random(11).NextBytes(data);
        return data;
    }

    private static TextureInfo Texture(int width, int height, int format, int length) => new("t", width, height, format, 1, 1, length, 0, "", 0, 0);

    [Theory]
    [InlineData(48, 4)]
    [InlineData(49, 5)]
    [InlineData(50, 6)]
    [InlineData(51, 8)]
    [InlineData(52, 10)]
    [InlineData(53, 12)]
    public void TallAstcTexturesMatchTheWholeDecode(int format, int side)
    {
        const int width = 37, height = 343;
        byte[] data = Random((width + side - 1) / side * ((height + side - 1) / side) * 16 + 5);

        var actual = TextureDecoder.ToRgba(Texture(width, height, format, data.Length), data);

        Assert.True(actual.IsOk, actual.Error);
        Assert.Equal(AstcDecoder.Decode(width, height, side, side, data).Value, actual.Value);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(121)]
    [InlineData(240)]
    [InlineData(333)]
    public void TallEtc2TexturesMatchTheWholeDecode(int height)
    {
        const int width = 30;
        byte[] data = Random(8 * ((height + 3) / 4) * 16);

        Assert.Equal(Etc2Decoder.Rgba8(width, height, data).Value, TextureDecoder.ToRgba(Texture(width, height, 47, data.Length), data).Value);
    }

    [Fact]
    public void ShortDataIsStillRefused()
    {
        Assert.False(TextureDecoder.ToRgba(Texture(32, 400, 47, 100), Random(100)).IsOk);
    }
}
