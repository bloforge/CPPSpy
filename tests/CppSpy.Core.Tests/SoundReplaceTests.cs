using System.Buffers.Binary;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class SoundReplaceTests
{
    private static byte[] Wav(int channels, int rate, int bits, ushort tag, byte[] data)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Bytes("RIFF"));
        Le(bytes, 36 + data.Length, 4);
        bytes.AddRange(Bytes("WAVEfmt "));
        Le(bytes, 16, 4);
        Le(bytes, tag, 2);
        Le(bytes, channels, 2);
        Le(bytes, rate, 4);
        Le(bytes, rate * channels * bits / 8, 4);
        Le(bytes, channels * bits / 8, 2);
        Le(bytes, bits, 2);
        bytes.AddRange(Bytes("data"));
        Le(bytes, data.Length, 4);
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    private static void Le(List<byte> bytes, long value, int width)
    {
        for (int i = 0; i < width; i++) bytes.Add((byte)(value >> (8 * i)));
    }

    private static byte[] Clip(string source, long offset, long size) =>
        new Writer().Prefixed("clip").I32(0).I32(1).I32(44100).I32(16).U32(BitConverter.SingleToUInt32Bits(0f)).Byte(0).Pad4()
            .I32(0).Byte(0).Byte(0).Byte(0).Pad4()
            .Prefixed(source).I64(offset).I64(size).I32(1).ToArray();

    [Fact]
    public void SixteenBitStereoPassesThroughUnchanged()
    {
        byte[] data = [1, 0, 2, 0, 0xFF, 0x7F, 0, 0x80];

        var pcm = WavReader.ToPcm16(Wav(2, 22050, 16, 1, data));

        Assert.True(pcm.IsOk, pcm.Error);
        Assert.Equal(2, pcm.Value!.Channels);
        Assert.Equal(22050, pcm.Value.Frequency);
        Assert.Equal(data, pcm.Value.Data);
    }

    [Fact]
    public void EightBitUnsignedIsCentredAndScaled()
    {
        var pcm = WavReader.ToPcm16(Wav(1, 8000, 8, 1, [0, 128, 255]));

        Assert.Equal(new byte[] { 0x00, 0x80, 0x00, 0x00, 0x00, 0x7F }, pcm.Value!.Data);
    }

    [Fact]
    public void TwentyFourBitKeepsTheTopSixteenBits()
    {
        var pcm = WavReader.ToPcm16(Wav(1, 8000, 24, 1, [0x11, 0x22, 0x33, 0xFF, 0xFF, 0x7F]));

        Assert.Equal(new byte[] { 0x22, 0x33, 0xFF, 0x7F }, pcm.Value!.Data);
    }

    [Fact]
    public void FloatSamplesAreScaledAndClamped()
    {
        var data = new List<byte>();
        foreach (float value in new[] { 1.0f, -1.0f, 2.0f })
            Le(data, BitConverter.SingleToInt32Bits(value), 4);

        var pcm = WavReader.ToPcm16(Wav(1, 8000, 32, 3, data.ToArray()));

        Assert.Equal(new byte[] { 0xFF, 0x7F, 0x01, 0x80, 0xFF, 0x7F }, pcm.Value!.Data);
    }

    [Fact]
    public void UnsupportedFormatIsRefused()
    {
        Assert.False(WavReader.ToPcm16(Wav(1, 8000, 12, 1, [0, 0])).IsOk);
        Assert.False(WavReader.ToPcm16(Bytes("not a wave file at all")).IsOk);
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(12345)]
    public void BankParsesBackToTheSameSamples(int frequency)
    {
        byte[] data = [1, 0, 2, 0, 3, 0, 4, 0];
        var pcm = new Pcm16Audio(2, frequency, data);

        var bank = SoundBankWriter.Build(pcm);

        Assert.True(bank.IsOk, bank.Error);
        var parsed = Fsb5.Parse(bank.Value!);
        Assert.True(parsed.IsOk, parsed.Error);
        Assert.Equal(Fsb5.Format.Pcm16, parsed.Value!.Format);
        var sample = Assert.Single(parsed.Value.Samples);
        Assert.Equal(2, sample.Channels);
        Assert.Equal(frequency, sample.Frequency);
        Assert.Equal(2, sample.Frames);
        Assert.Equal(data, sample.Data);
    }

    [Fact]
    public void ClipFieldsAreRewrittenAndReadBack()
    {
        byte[] original = Clip("res.resource", 0, 0);
        var pcm = new Pcm16Audio(2, 22050, new byte[16]);

        var rewritten = AudioClipEncoder.Rewrite(original, true, pcm, "res.resource", 64, 300);

        Assert.True(rewritten.IsOk, rewritten.Error);
        var info = AudioClipReader.ParseFields(rewritten.Value!, true);
        Assert.True(info.IsOk, info.Error);
        Assert.Equal("clip", info.Value!.Name);
        Assert.Equal(2, info.Value.Channels);
        Assert.Equal(22050, info.Value.Frequency);
        Assert.Equal(16, info.Value.BitsPerSample);
        Assert.Equal(4f / 22050f, info.Value.Length, 6);
        Assert.Equal("res.resource", info.Value.Source);
        Assert.Equal(64, info.Value.Offset);
        Assert.Equal(300, info.Value.Size);
        Assert.Equal(0, info.Value.CompressionFormat);
    }

    [Fact]
    public void AlignmentOfResourceOffsetsIsSixteen()
    {
        Assert.Equal(0, AudioClipEncoder.AlignResource(0));
        Assert.Equal(16, AudioClipEncoder.AlignResource(1));
        Assert.Equal(32, AudioClipEncoder.AlignResource(17));
    }

    [Fact]
    public void ChangesListKindSizesAndUndoAll()
    {
        byte[] text = new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray();
        var catalog = AssetCatalog.Load([("level0", BuildSerialized(17, [(49, false)], [(1, 0, text)]))]);
        var row = catalog.Rows.Single();
        var session = new AssetEditSession();
        session.Stage(row, Bytes("hello world"), "text");

        var changes = session.Changes;

        var change = Assert.Single(changes);
        Assert.Equal("text", change.Kind);
        Assert.Equal(row.Object.Size, change.Before);
        Assert.Equal(11, change.After);
        session.UndoAll();
        Assert.Empty(session.Changes);
        Assert.Equal(0, session.Count);
    }
}
