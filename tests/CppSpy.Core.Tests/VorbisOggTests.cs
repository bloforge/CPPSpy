using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class VorbisOggTests
{
    private static byte[] Page(long granule, uint serial, params byte[][] packets)
    {
        var segments = new List<byte>();
        var body = new List<byte>();
        foreach (byte[] packet in packets)
        {
            int remaining = packet.Length;
            while (remaining >= 255)
            {
                segments.Add(255);
                remaining -= 255;
            }
            segments.Add((byte)remaining);
            body.AddRange(packet);
        }

        var page = new List<byte> { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0, 0 };
        page.AddRange(BitConverter.GetBytes(granule));
        page.AddRange(BitConverter.GetBytes(serial));
        page.AddRange(BitConverter.GetBytes(0u));
        page.AddRange(BitConverter.GetBytes(0u));
        page.Add((byte)segments.Count);
        page.AddRange(segments);
        page.AddRange(body);
        return page.ToArray();
    }

    [Fact]
    public void PacketsSpanningLacingValuesAreJoined()
    {
        byte[] long300 = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        byte[] short3 = [1, 2, 3];
        byte[] file = Page(42, 7, short3, long300);
        var result = VorbisOggReader.Read(file);
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(2, result.Value!.Packets.Count);
        Assert.Equal(short3, result.Value.Packets[0]);
        Assert.Equal(long300, result.Value.Packets[1]);
        Assert.Equal(42, result.Value.LastGranule);
    }

    [Fact]
    public void PacketEndingExactlyOnLacingBoundaryIsKeptWhole()
    {
        byte[] packet = Enumerable.Repeat((byte)9, 255).ToArray();
        var result = VorbisOggReader.Read(Page(-1, 1, packet));
        Assert.True(result.IsOk);
        Assert.Single(result.Value!.Packets);
        Assert.Equal(packet, result.Value.Packets[0]);
        Assert.Equal(-1, result.Value.LastGranule);
    }

    [Fact]
    public void SecondLogicalStreamIsIgnored()
    {
        byte[] file = [.. Page(10, 1, [5]), .. Page(20, 2, [6, 6])];
        var result = VorbisOggReader.Read(file);
        Assert.True(result.IsOk);
        Assert.Single(result.Value!.Packets);
        Assert.Equal(10, result.Value.LastGranule);
    }

    [Fact]
    public void MissingCapturePatternIsRefused()
    {
        byte[] file = Page(1, 1, [1]);
        file[0] = (byte)'X';
        var result = VorbisOggReader.Read(file);
        Assert.False(result.IsOk);
        Assert.Equal("ogg page capture pattern is missing", result.Error);
    }

    [Fact]
    public void TruncatedPageDataIsRefused()
    {
        byte[] file = Page(1, 1, [1, 2, 3, 4]);
        var result = VorbisOggReader.Read(file[..^2]);
        Assert.False(result.IsOk);
        Assert.Equal("ogg page data is truncated", result.Error);
    }

    [Fact]
    public void NonVorbisFileIsRefusedByDecodeToWav()
    {
        var result = VorbisOgg.DecodeToWav([1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.False(result.IsOk);
    }

    [Theory]
    [InlineData(0f, (short)0)]
    [InlineData(0.5f, (short)16384)]
    [InlineData(-1f, (short)-32767)]
    [InlineData(1.5f, (short)32767)]
    [InlineData(-0.25f, (short)-8192)]
    public void FloatSamplesConvertToSixteenBitWithRounding(float value, short expected)
    {
        Assert.Equal(expected, VorbisOgg.ToPcm16(value));
    }
}
