using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class VorbisReaderTests
{
    [Fact]
    public void ReadCrossesByteBoundariesLeastSignificantBitFirst()
    {
        var reader = new VorbisBitReader([0xff, 0x0f, 0xa5]);
        Assert.Equal(0x3u, reader.Read(2));
        Assert.Equal(0x3fu, reader.Read(6));
        Assert.Equal(0x50fu, reader.Read(12));
        Assert.Equal(4, reader.BitsLeft);
    }

    [Fact]
    public void PeekDoesNotConsume()
    {
        var reader = new VorbisBitReader([0xb4]);
        Assert.Equal(0x34u, reader.Peek(6));
        Assert.Equal(8, reader.BitsLeft);
        reader.Consume(2);
        Assert.Equal(0x2du, reader.Read(6));
    }

    [Fact]
    public void ReadPastEndIsRefused()
    {
        var reader = new VorbisBitReader([0x01]);
        reader.Skip(7);
        Assert.Throws<VorbisFormatException>(() => reader.Read(2));
        Assert.False(reader.ReadBit());
        Assert.Throws<VorbisFormatException>(() => reader.ReadBit());
    }

    [Fact]
    public void ResetReusesReaderForAnotherPacket()
    {
        var reader = new VorbisBitReader([0x01]);
        Assert.True(reader.ReadBit());
        reader.Reset([0x02]);
        Assert.False(reader.ReadBit());
        Assert.Equal(1u, reader.Read(2));
    }

    [Fact]
    public void LongCodesDecodeThroughSlowPathAndShortCodesThroughTable()
    {
        int[] lengths = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 11];
        var codes = CanonicalCodes(lengths);
        var writer = new VorbisBitWriter().Write(0x564342, 24).Write(1, 16).Write((uint)lengths.Length, 24).WriteBit(false).WriteBit(false);
        foreach (int length in lengths) writer.Write((uint)(length - 1), 5);
        writer.Write(0, 4);
        var book = VorbisCodebook.Read(new VorbisBitReader(writer.ToBytes()));

        var stream = new VorbisBitWriter();
        var sequence = new[] { 11, 0, 10, 5, 11, 1, 9 };
        foreach (int entry in sequence)
        {
            for (int bit = lengths[entry] - 1; bit >= 0; bit--) stream.WriteBit(((codes[entry] >> bit) & 1) != 0);
        }
        var reader = new VorbisBitReader(stream.ToBytes());
        foreach (int entry in sequence) Assert.Equal(entry, book.DecodeEntry(reader));
    }

    private static long[] CanonicalCodes(int[] lengths)
    {
        int max = lengths.Max();
        var count = new int[max + 2];
        foreach (int length in lengths) count[length]++;
        var next = new long[max + 2];
        long code = 0;
        for (int bits = 1; bits <= max; bits++)
        {
            code = (code + count[bits - 1]) << 1;
            next[bits] = code;
        }
        var result = new long[lengths.Length];
        for (int i = 0; i < lengths.Length; i++) result[i] = next[lengths[i]]++;
        return result;
    }
}
