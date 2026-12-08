using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class VideoClipReaderTests
{
    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];

        public Writer U16(ushort value) { _bytes.AddRange(BitConverter.GetBytes(value)); return this; }
        public Writer U32(uint value) { _bytes.AddRange(BitConverter.GetBytes(value)); return this; }
        public Writer I64(long value) { _bytes.AddRange(BitConverter.GetBytes(value)); return this; }
        public Writer Bool(bool value) { _bytes.Add((byte)(value ? 1 : 0)); return this; }
        public Writer Align() { while (_bytes.Count % 4 != 0) _bytes.Add(0); return this; }
        public Writer Raw(byte[] value) { _bytes.AddRange(value); return this; }

        public Writer Str(string text)
        {
            byte[] chars = Encoding.UTF8.GetBytes(text);
            U32((uint)chars.Length);
            _bytes.AddRange(chars);
            return Align();
        }

        public byte[] Done() => _bytes.ToArray();
    }

    private static Writer Head(Writer writer, string name, string path)
    {
        writer.Str(name).Str(path).U32(2).U32(2).U32(4).U32(4);
        return writer;
    }

    private static byte[] Modern(bool withShader, bool srgb, byte[] inline)
    {
        var writer = Head(new Writer(), "clip", "");
        writer.U32(1).U32(1);
        writer.Raw(BitConverter.GetBytes(25.0));
        writer.I64(7).U32(1);
        writer.U32(1).U16(2).Align();
        writer.U32(1).U32(48000);
        writer.U32(1).Str("en");
        if (withShader) writer.U32(1).U32(0).I64(0x1234);
        else writer.U32(0);
        writer.Str("").I64(0).I64(inline.Length).Bool(false).Bool(srgb);
        return writer.Raw(inline).Done();
    }

    [Fact]
    public void ReadsAModernClipWithInlineData()
    {
        var bytes = Modern(true, true, Encoding.ASCII.GetBytes("abc"));

        var result = VideoClipReader.ParseFields(bytes, false, "2021.3.45f2");

        Assert.True(result.IsOk, result.Error);
        var info = result.Value!;
        Assert.Equal("clip", info.Name);
        Assert.Equal(2u, info.ProxyWidth);
        Assert.Equal(4u, info.Height);
        Assert.Equal(25.0, info.FrameRate);
        Assert.Equal(7ul, info.FrameCount);
        Assert.Equal(1, info.Format);
        Assert.Equal(new ushort[] { 2 }, info.AudioChannels);
        Assert.Equal(new uint[] { 48000 }, info.AudioSampleRates);
        Assert.Equal(new[] { "en" }, info.AudioLanguages);
        Assert.Equal(Encoding.ASCII.GetBytes("abc"), info.Inline);
        Assert.True(info.Srgb);
        Assert.False(info.HasSplitAlpha);
    }

    [Fact]
    public void OlderVersionsHaveNoShaderListOrSrgbFlag()
    {
        var writer = Head(new Writer(), "old", "");
        writer.U32(1).U32(1);
        writer.Raw(BitConverter.GetBytes(12.0));
        writer.I64(3).U32(1);
        writer.U32(0).Align();
        writer.U32(0);
        writer.U32(0);
        writer.Str("res").I64(16).I64(5).Bool(true);

        var result = VideoClipReader.ParseFields(writer.Done(), false, "2019.4.1f1");

        Assert.True(result.IsOk, result.Error);
        Assert.Equal("res", result.Value!.Source);
        Assert.Equal(16, result.Value.Offset);
        Assert.Equal(5, result.Value.Size);
        Assert.False(result.Value.Srgb);
        Assert.True(result.Value.HasSplitAlpha);
        Assert.Null(result.Value.Inline);
    }

    [Fact]
    public void InlineSizePastTheObjectIsRefused()
    {
        var bytes = Modern(true, true, Encoding.ASCII.GetBytes("abc"));
        int sizeAt = bytes.Length - 5 - 8;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(sizeAt, 8), 4096);

        var result = VideoClipReader.ParseFields(bytes, false, "2021.3.45f2");

        Assert.False(result.IsOk);
    }

    [Fact]
    public void HugeShaderCountIsRefused()
    {
        var writer = Head(new Writer(), "clip", "");
        writer.U32(1).U32(1).Raw(BitConverter.GetBytes(25.0)).I64(1).U32(1);
        writer.U32(0).Align();
        writer.U32(0);
        writer.U32(0);
        writer.U32(int.MaxValue);

        var result = VideoClipReader.ParseFields(writer.Done(), false, "2021.3.45f2");

        Assert.False(result.IsOk);
    }

    [Fact]
    public void UnknownUnityVersionIsRefused()
    {
        Assert.False(VideoClipReader.ParseFields([0, 0, 0, 0], false, "unknown").IsOk);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m' }, ".mp4")]
    [InlineData(new byte[] { 0, 0, 0, 0x14, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'q', (byte)'t', (byte)' ', (byte)' ' }, ".mov")]
    [InlineData(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0, 0, 0, 0 }, ".webm")]
    [InlineData(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0, 0, 0, 0 }, ".ogv")]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, ".bin")]
    public void ContainerIsFoundFromItsMagic(byte[] data, string extension)
    {
        Assert.Equal(extension, VideoClipReader.ContainerExtension(data));
    }
}
