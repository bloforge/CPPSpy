using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class FsbVorbisOggTests
{
    private const uint MonoCrc = 0x84199294;
    private const uint StereoCrc = 0xB6B3868B;

    [Fact]
    public void ParsesTheModesOfAMonoSetupToTheExactEnd()
    {
        var modes = VorbisSetupModes.Parse(FsbVorbisSetups.Find(MonoCrc).Value!, 1);

        Assert.True(modes.IsOk, modes.Error);
        Assert.NotEmpty(modes.Value!.LongBlocks);
        Assert.True(modes.Value.ModeBits >= 0 && (1 << modes.Value.ModeBits) >= modes.Value.LongBlocks.Count);
    }

    [Fact]
    public void ParsesTheModesOfAStereoSetupToTheExactEnd()
    {
        var modes = VorbisSetupModes.Parse(FsbVorbisSetups.Find(StereoCrc).Value!, 2);

        Assert.True(modes.IsOk, modes.Error);
        Assert.NotEmpty(modes.Value!.LongBlocks);
    }

    [Fact]
    public void RejectsASetupWithoutTheVorbisSignature()
    {
        Assert.Equal("vorbis setup header is not valid", VorbisSetupModes.Parse([0x01, 0x76, 0x6F, 0x72, 0x62, 0x69, 0x73], 1).Error);
    }

    [Fact]
    public void AudioPacketsGiveTheSamplesOfEachBlockPair()
    {
        var modes = new VorbisSetupModes(1, [false, true]);

        var positions = FsbVorbisOgg.Positions([[0x00], [0x02], [0x00]], modes);

        Assert.True(positions.IsOk, positions.Error);
        Assert.Equal(new long[] { 0, 576, 1152 }, positions.Value);
    }

    [Fact]
    public void PositionsRefuseNonAudioPacketsAndBadModes()
    {
        var modes = new VorbisSetupModes(1, [false, true]);

        Assert.Equal("vorbis packet is not audio", FsbVorbisOgg.Positions([[0x01]], modes).Error);
        Assert.Equal("vorbis packet mode is out of range", FsbVorbisOgg.Positions([[0x04], [0x00]], new VorbisSetupModes(2, [false, true])).Error);
    }

    [Fact]
    public void BuildsAnOggStreamEndingAtTheFrameCount()
    {
        var sample = new Fsb5.Sample(2, 44100, 1000, [0x01, 0x00, 0x00, 0x01, 0x00, 0x02, 0x01, 0x00, 0x00], StereoCrc);

        var ogg = FsbVorbisOgg.Build(sample);

        Assert.True(ogg.IsOk, ogg.Error);
        var bytes = ogg.Value!;
        Assert.Equal("OggS"u8.ToArray(), bytes.AsSpan(0, 4).ToArray());
        Assert.Equal(0x02, bytes[5]);
        Assert.Equal(1000ul, LastGranule(bytes));
    }

    [Fact]
    public void BuildRefusesASampleWithoutAVorbisChunk()
    {
        var sample = new Fsb5.Sample(2, 44100, 1000, [0x01, 0x00, 0x00]);

        Assert.Equal("sample has no vorbis chunk", FsbVorbisOgg.Build(sample).Error);
    }

    private static ulong LastGranule(byte[] bytes)
    {
        ulong granule = 0;
        int at = 0;
        while (at < bytes.Length)
        {
            int count = bytes[at + 26];
            int body = 0;
            for (int i = 0; i < count; i++) body += bytes[at + 27 + i];
            granule = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at + 6));
            at += 27 + count + body;
        }
        return granule;
    }
}
