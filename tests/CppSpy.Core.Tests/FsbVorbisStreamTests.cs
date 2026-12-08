using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class FsbVorbisStreamTests
{
    private const uint SampleCrc = 0x84199294;

    [Fact]
    public void FindsTheSetupHeaderForAKnownCrc()
    {
        var setup = FsbVorbisSetups.Find(SampleCrc);

        Assert.True(setup.IsOk, setup.Error);
        Assert.Equal(new byte[] { 0x05, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' }, setup.Value!.Take(7));
        Assert.True(setup.Value!.Length > 1000);
    }

    [Fact]
    public void RefusesAnUnknownCrcWithItsValue()
    {
        Assert.Equal("no vorbis setup header for fsb crc 0x00000001", FsbVorbisSetups.Find(1).Error);
    }

    [Fact]
    public void ParsesTheVorbisChunkOfASampleHeader()
    {
        byte[] bank = Bank(sampleHeaders: [SampleHeader(next: true, frequencyIndex: 8, channels: 2, offset: 0, frames: 100), VorbisChunk(SampleCrc)], data: [0x02, 0x00, 0x00, 0x00, 0x00]);

        var result = Fsb5.Parse(bank);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(Fsb5.Format.Vorbis, result.Value!.Format);
        var sample = Assert.Single(result.Value.Samples);
        Assert.Equal(SampleCrc, sample.VorbisCrc);
        Assert.Equal(44100, sample.Frequency);
    }

    [Fact]
    public void IdentificationHeaderMatchesTheVorbisLayout()
    {
        byte[] expected =
        [
            0x01, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s', 0, 0, 0, 0,
            0x02, 0x44, 0xAC, 0x00, 0x00,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0xB8, 0x01,
        ];

        Assert.Equal(expected, FsbVorbisStream.BuildIdentificationHeader(2, 44100));
    }

    [Fact]
    public void CommentHeaderIsAnEmptyVorbisComment()
    {
        byte[] expected = [0x03, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s', 0, 0, 0, 0, 0, 0, 0, 0, 0x01];

        Assert.Equal(expected, FsbVorbisStream.BuildCommentHeader());
    }

    [Fact]
    public void ReadsPacketsWithTwoByteSizes()
    {
        byte[] data = [0x01, 0x00, 0xAA, 0x02, 0x00, 0xBB, 0xCC, 0x00, 0x00, 0x55];

        var packets = FsbVorbisStream.ReadPackets(data).Value!;

        Assert.Equal(new[] { new byte[] { 0xAA }, new byte[] { 0xBB, 0xCC } }, packets);
    }

    [Fact]
    public void RejectsPacketsThatRunPastTheSample()
    {
        Assert.Equal("vorbis packet is out of range of its sample", FsbVorbisStream.ReadPackets([0x05, 0x00, 0x01]).Error);
        Assert.Equal("vorbis sample has no packets", FsbVorbisStream.ReadPackets([0x00, 0x00]).Error);
    }

    [Fact]
    public void ReadRequiresAKnownSetup()
    {
        var sample = new Fsb5.Sample(1, 44100, 10, [0x01, 0x00, 0x00], 1);

        Assert.Equal("no vorbis setup header for fsb crc 0x00000001", FsbVorbisStream.Read(sample).Error);
        Assert.Equal("sample has no vorbis chunk", FsbVorbisStream.Read(new Fsb5.Sample(1, 44100, 10, [])).Error);
    }

    [Fact]
    public void ReadBuildsTheThreeHeadersAndThePackets()
    {
        var sample = new Fsb5.Sample(2, 44100, 10, [0x01, 0x00, 0x00], SampleCrc);

        var stream = FsbVorbisStream.Read(sample);

        Assert.True(stream.IsOk, stream.Error);
        Assert.Equal(FsbVorbisStream.BuildIdentificationHeader(2, 44100), stream.Value!.IdentificationHeader);
        Assert.Equal(FsbVorbisStream.BuildCommentHeader(), stream.Value.CommentHeader);
        Assert.Equal(FsbVorbisSetups.Find(SampleCrc).Value, stream.Value.SetupHeader);
        Assert.Equal(new[] { new byte[] { 0x00 } }, stream.Value.Packets);
    }

    private static byte[] Bank(byte[][] sampleHeaders, byte[] data)
    {
        var headers = sampleHeaders.SelectMany(h => h).ToArray();
        var bytes = new List<byte>();
        bytes.AddRange("FSB5"u8.ToArray());
        bytes.AddRange(LittleEndian(1, 1, headers.Length, 0, data.Length, 15));
        bytes.AddRange(new byte[32]);
        bytes.AddRange(headers);
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    private static byte[] SampleHeader(bool next, int frequencyIndex, int channels, long offset, long frames)
    {
        ulong raw = (next ? 1UL : 0UL) | ((ulong)frequencyIndex << 1) | ((ulong)(channels - 1) << 5) | ((ulong)(offset / 16) << 6) | ((ulong)frames << 34);
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, raw);
        return bytes;
    }

    private static byte[] VorbisChunk(uint crc)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (11u << 25) | (4u << 1));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), crc);
        return bytes;
    }

    private static byte[] LittleEndian(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }
}
