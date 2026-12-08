using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class OggWriterTests
{
    [Fact]
    public void Crc32MatchesTheOggCheckValue()
    {
        Assert.Equal(0x89A1897Fu, OggWriter.Crc("123456789"u8));
        Assert.Equal(0u, OggWriter.Crc([]));
    }

    [Fact]
    public void WritesASinglePageWithItsChecksum()
    {
        byte[] expected =
        [
            0x4F, 0x67, 0x67, 0x53, 0x00, 0x06, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x06, 0x7B, 0x7B, 0xEE, 0x01, 0x03, 0x01, 0x02, 0x03,
        ];

        var bytes = OggWriter.Write(1, [new OggWriter.Packet([1, 2, 3], 5, true)]);

        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void ALengthOf255GetsAZeroTerminatingSegment()
    {
        var bytes = OggWriter.Write(1, [new OggWriter.Packet(new byte[255], 0, true)]);

        var page = Pages(bytes).Single();
        Assert.Equal(2, page.Lacing.Count);
        Assert.Equal(new byte[] { 255, 0 }, page.Lacing);
    }

    [Fact]
    public void ALongPacketContinuesOnTheNextPage()
    {
        var bytes = OggWriter.Write(1, [new OggWriter.Packet(new byte[70000], 9, true)]);

        var pages = Pages(bytes);
        Assert.Equal(2, pages.Count);
        Assert.Equal(0x02, pages[0].Flags);
        Assert.Equal(ulong.MaxValue, pages[0].Granule);
        Assert.Equal(255, pages[0].Lacing.Count);
        Assert.Equal(0x05, pages[1].Flags);
        Assert.Equal(9ul, pages[1].Granule);
        Assert.Equal(20, pages[1].Lacing.Count);
        Assert.Equal(70000, pages.Sum(page => page.Body));
    }

    [Fact]
    public void TwoShortPacketsShareOnePage()
    {
        var bytes = OggWriter.Write(7, [new OggWriter.Packet(new byte[10], 1, false), new OggWriter.Packet(new byte[10], 2, true)]);

        var pages = Pages(bytes);
        Assert.Single(pages);
        Assert.Equal(7u, pages[0].Serial);
        Assert.Equal(2, pages[0].Lacing.Count);
        Assert.Equal(0x06, pages[0].Flags);
    }

    private sealed record Page(byte Flags, ulong Granule, uint Serial, List<byte> Lacing, int Body);

    private static List<Page> Pages(byte[] bytes)
    {
        var pages = new List<Page>();
        int at = 0;
        while (at < bytes.Length)
        {
            Assert.Equal("OggS"u8.ToArray(), bytes.AsSpan(at, 4).ToArray());
            int count = bytes[at + 26];
            var lacing = bytes.AsSpan(at + 27, count).ToArray().ToList();
            int body = lacing.Sum(value => value);
            pages.Add(new Page(bytes[at + 5], BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at + 6)), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 14)), lacing, body));
            at += 27 + count + body;
        }
        return pages;
    }
}
