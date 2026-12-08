using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class VorbisHeaderTests
{
    private static byte[] Packet(byte type, VorbisBitWriter body) =>
        new[] { type, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' }.Concat(body.ToBytes()).ToArray();

    private static byte[] Identification(int channels, uint rate, byte blockSizes, bool framing = true)
    {
        var body = new VorbisBitWriter().Write(0, 32).Write((uint)channels, 8).Write(rate, 32)
            .Write(0, 32).Write(0, 32).Write(0, 32).Write(blockSizes, 8).WriteBit(framing);
        return Packet(1, body);
    }

    [Fact]
    public void IdentificationReadsChannelsRateAndBlockSizes()
    {
        var result = VorbisIdentification.Parse(Identification(2, 44100, 0xb8));
        Assert.True(result.IsOk);
        Assert.Equal(2, result.Value!.Channels);
        Assert.Equal(44100, result.Value.SampleRate);
        Assert.Equal(256, result.Value.BlockSizeShort);
        Assert.Equal(2048, result.Value.BlockSizeLong);
    }

    [Fact]
    public void IdentificationRefusesShortBlockLargerThanLongBlock()
    {
        var result = VorbisIdentification.Parse(Identification(1, 8000, 0x8b));
        Assert.False(result.IsOk);
        Assert.Equal("vorbis block sizes are not valid", result.Error);
    }

    [Fact]
    public void IdentificationRefusesMissingFramingBit()
    {
        var result = VorbisIdentification.Parse(Identification(1, 8000, 0xb8, framing: false));
        Assert.False(result.IsOk);
    }

    [Fact]
    public void Float32UnpackUsesVorbisExponentBias()
    {
        var one = new VorbisBitReader([0x01, 0x00, 0x80, 0x62]);
        Assert.Equal(1f, one.ReadFloat32());
        var minusOne = new VorbisBitReader([0x01, 0x00, 0x80, 0xe2]);
        Assert.Equal(-1f, minusOne.ReadFloat32());
    }

    private static byte[] Codebook(bool ordered, Action<VorbisBitWriter> lengths)
    {
        var writer = new VorbisBitWriter().Write(0x564342, 24).Write(1, 16).Write(4, 24).WriteBit(ordered);
        if (!ordered) writer.WriteBit(false);
        lengths(writer);
        writer.Write(0, 4);
        return writer.ToBytes();
    }

    private static int[] DecodeBits(byte[] codebookBytes, params bool[] bits)
    {
        var book = VorbisCodebook.Read(new VorbisBitReader(codebookBytes));
        var codes = new VorbisBitWriter();
        foreach (bool bit in bits) codes.WriteBit(bit);
        var reader = new VorbisBitReader(codes.ToBytes());
        return [book.DecodeEntry(reader), book.DecodeEntry(reader), book.DecodeEntry(reader), book.DecodeEntry(reader)];
    }

    [Fact]
    public void HuffmanOrderedLengthsDecodeToCanonicalCodes()
    {
        byte[] bytes = Codebook(true, w => w.Write(1, 5).Write(4, 3));
        Assert.Equal(new[] { 0, 1, 2, 3 }, DecodeBits(bytes, false, false, false, true, true, false, true, true));
    }

    [Fact]
    public void HuffmanUnorderedLengthsDecodeToCanonicalCodes()
    {
        byte[] bytes = Codebook(false, w => w.Write(0, 5).Write(1, 5).Write(2, 5).Write(2, 5));
        Assert.Equal(new[] { 0, 1, 2, 3 }, DecodeBits(bytes, false, true, false, true, true, false, true, true, true));
    }

    private static byte[] Setup(int floorType = 1, bool framing = true)
    {
        var body = new VorbisBitWriter()
            .Write(0, 8)
            .Write(0x564342, 24).Write(1, 16).Write(2, 24).WriteBit(false).WriteBit(false).Write(0, 5).Write(0, 5).Write(0, 4)
            .Write(0, 6).Write(0, 16)
            .Write(0, 6).Write((uint)floorType, 16).Write(0, 5).Write(0, 2).Write(0, 4)
            .Write(0, 6).Write(0, 16).Write(0, 24).Write(0, 24).Write(0, 24).Write(0, 6).Write(0, 8).Write(0, 3).WriteBit(false)
            .Write(0, 6).Write(0, 16).WriteBit(false).WriteBit(false).Write(0, 2).Write(0, 8).Write(0, 8).Write(0, 8)
            .Write(0, 6).WriteBit(false).Write(0, 16).Write(0, 16).Write(0, 8)
            .WriteBit(framing);
        return Packet(5, body);
    }

    [Fact]
    public void SetupHeaderWithOneOfEachPartParses()
    {
        var result = VorbisSetup.Parse(Setup(), 1);
        Assert.True(result.IsOk, result.Error);
        Assert.Single(result.Value!.Codebooks);
        Assert.Single(result.Value.Floors);
        Assert.Single(result.Value.Residues);
        Assert.Single(result.Value.Mappings);
        Assert.Single(result.Value.Modes);
        Assert.False(result.Value.Modes[0].BlockFlag);
    }

    [Fact]
    public void SetupRefusesFloor0()
    {
        var result = VorbisSetup.Parse(Setup(floorType: 0), 1);
        Assert.False(result.IsOk);
        Assert.Equal("floor 0 is not supported", result.Error);
    }

    [Fact]
    public void SetupRefusesMissingFramingBit()
    {
        var result = VorbisSetup.Parse(Setup(framing: false), 1);
        Assert.False(result.IsOk);
    }

    [Fact]
    public void SetupRefusesTruncatedHeader()
    {
        byte[] bytes = Setup();
        var result = VorbisSetup.Parse(bytes[..(bytes.Length / 2)], 1);
        Assert.False(result.IsOk);
    }
}
