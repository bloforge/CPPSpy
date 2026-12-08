using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextureReaderTests
{
    private sealed class Le
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public Le I32(int value) => Add(BitConverter.GetBytes(value));

        public Le U32(uint value) => Add(BitConverter.GetBytes(value));

        public Le I64(long value) => Add(BitConverter.GetBytes(value));

        public Le F32(float value) => Add(BitConverter.GetBytes(value));

        public Le Bool(bool value) => Add([(byte)(value ? 1 : 0)]);

        public Le Str(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            I32(data.Length);
            Add(data);
            return Align4();
        }

        public Le Raw(params byte[] data) => Add(data);

        public Le Align4()
        {
            while (_bytes.Count % 4 != 0) _bytes.Add(0);
            return this;
        }

        public byte[] ToArray() => _bytes.ToArray();

        private Le Add(byte[] data)
        {
            _bytes.AddRange(data);
            return this;
        }
    }

    private static Le Settings(Le writer) => writer.I32(1).I32(0).F32(0f).I32(1).I32(1).I32(1);

    private static byte[] Layout2019(int width, int height, byte[] data)
    {
        var writer = new Le().Str("tex").I32(0).Bool(false).Align4();
        writer.I32(width).I32(height).I32(32).I32(4).I32(1).Bool(true).Bool(false).Bool(false).Align4();
        writer.I32(0).I32(1).I32(2);
        Settings(writer);
        writer.I32(0).I32(1).I32(data.Length).Raw(data);
        return writer.ToArray();
    }

    private static byte[] StreamedLayout2020(string path)
    {
        var writer = new Le().Str("tex").I32(0).Bool(false).Bool(false).Align4();
        writer.I32(4).I32(2).I32(32).I32(0).I32(4).I32(1).Bool(true).Bool(false).Bool(false).Bool(false).Align4();
        writer.I32(0).I32(1).I32(2);
        Settings(writer);
        writer.I32(0).I32(1);
        writer.I32(3).Raw(9, 9, 9).Align4();
        writer.I32(0).I64(0x1234).U32(64).Str(path);
        return writer.ToArray();
    }

    [Fact]
    public void ReadsInlineTextureHeaderFor2019()
    {
        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8];
        var result = TextureReader.Read(Layout2019(4, 2, data), "2019.4.31f1", bigEndian: false);

        Assert.True(result.IsOk, result.Error);
        var info = result.Value!;
        Assert.Equal("tex", info.Name);
        Assert.Equal(4, info.Width);
        Assert.Equal(2, info.Height);
        Assert.Equal(4, info.Format);
        Assert.Equal("RGBA32", TextureFormats.Name(info.Format));
        Assert.Equal(1, info.MipCount);
        Assert.Equal(1, info.ImageCount);
        Assert.Equal(8, info.DataSize);
        Assert.Equal(Layout2019(4, 2, data).Length - 8, info.DataOffset);
        Assert.False(info.IsStreamed);
    }

    [Fact]
    public void ReadsStreamedTextureFor2020FromTheResourceFile()
    {
        var result = TextureReader.Read(StreamedLayout2020("archive:/CAB-1/CAB-1.resS"), "2020.2.1f1", bigEndian: false);

        Assert.True(result.IsOk, result.Error);
        var info = result.Value!;
        Assert.True(info.IsStreamed);
        Assert.Equal("archive:/CAB-1/CAB-1.resS", info.StreamPath);
        Assert.Equal(0x1234, info.StreamOffset);
        Assert.Equal(64u, info.StreamSize);
        Assert.Equal(0, info.DataSize);
        Assert.Equal(4, info.Width);
        Assert.Equal(2, info.Height);
    }

    [Fact]
    public void RefusesTexturesOlderThan2017_3() =>
        Assert.Equal("textures from unity 2016.4.0f1 are not supported",
            TextureReader.Read(Layout2019(4, 2, [1]), "2016.4.0f1", false).Error);

    [Fact]
    public void RefusesAnUnknownUnityVersion() =>
        Assert.Equal("unity version later is not recognised", TextureReader.Read(Layout2019(4, 2, [1]), "later", false).Error);

    [Theory]
    [InlineData(0, 2)]
    [InlineData(4, 0)]
    [InlineData(16385, 2)]
    public void RefusesAnImpossibleSize(int width, int height) =>
        Assert.Equal($"texture size {width}x{height} is not valid", TextureReader.Read(Layout2019(width, height, [1]), "2019.4.31f1", false).Error);

    [Fact]
    public void RefusesDataThatRunsPastTheObject()
    {
        byte[] bytes = Layout2019(4, 2, [1, 2, 3, 4, 5, 6, 7, 8]);
        byte[] truncated = bytes[..(bytes.Length - 3)];

        Assert.False(TextureReader.Read(truncated, "2019.4.31f1", false).IsOk);
    }

    [Fact]
    public void RefusesAnEmptyObject() =>
        Assert.False(TextureReader.Read([], "2019.4.31f1", false).IsOk);

    [Fact]
    public void ParsesUnityVersionsWithAndWithoutSuffixes()
    {
        Assert.Equal((2021, 3), TextureReader.ParseVersion("2021.3.5f1"));
        Assert.Equal((2018, 4), TextureReader.ParseVersion("2018.4b11"));
        Assert.Null(TextureReader.ParseVersion("2021"));
    }

    [Theory]
    [InlineData("2022.3.62f2", "040000000000000010000000100000000001000000000000010000000100000000000000000000000000000000000000010000000200000001000000010000000000000000000000000000000000000000000000000000000000000000000000901617000000000000010000")]
    [InlineData("6000.0.78f1", "0000000010000000100000000001000000000000010000000100000000000000000000000000000000000000010000000200000001000000010000000000000000000000000000000000000000000000000000000000000000000000901617000000000000010000")]
    public void NewerUnityLayoutsAreRead(string version, string fields)
    {
        byte[] header = [3, 0, 0, 0, (byte)'t', (byte)'e', (byte)'x', 0];
        byte[] path = [6, 0, 0, 0, (byte)'a', (byte)'.', (byte)'r', (byte)'e', (byte)'s', (byte)'S', 0, 0];
        byte[] bytes = [.. header, .. Convert.FromHexString(fields), .. path];

        var texture = TextureReader.Read(bytes, version, bigEndian: false);

        Assert.True(texture.IsOk, texture.Error);
        Assert.Equal((16, 16, 1, 1, "a.resS", 0x171690L, 256u), (texture.Value!.Width, texture.Value.Height, texture.Value.Format, texture.Value.MipCount, texture.Value.StreamPath, texture.Value.StreamOffset, texture.Value.StreamSize));
    }
}
