using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CompressedBlobTests
{
    [Theory]
    [InlineData(new byte[] { 0x03 }, 0x03u)]
    [InlineData(new byte[] { 0x7F }, 0x7Fu)]
    [InlineData(new byte[] { 0x80, 0x80 }, 0x80u)]
    [InlineData(new byte[] { 0xBF, 0xFF }, 0x3FFFu)]
    [InlineData(new byte[] { 0xC0, 0x00, 0x40, 0x00 }, 0x4000u)]
    [InlineData(new byte[] { 0xDF, 0xFF, 0xFF, 0xFF }, 0x1FFFFFFFu)]
    public void DecodesUnsignedSpecExamples(byte[] encoded, uint expected)
    {
        int position = 0;
        Assert.True(Constants.TryCompressedUInt32(encoded, ref position, out uint value));
        Assert.Equal(expected, value);
        Assert.Equal(encoded.Length, position);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF }, uint.MaxValue)]
    [InlineData(new byte[] { 0xFE }, uint.MaxValue - 1)]
    public void NullAndSpecialMarkersDecodeToSentinels(byte[] encoded, uint expected)
    {
        int position = 0;
        Assert.True(Constants.TryCompressedUInt32(encoded, ref position, out uint value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(new byte[] { 0x06 }, 3)]
    [InlineData(new byte[] { 0x00 }, 0)]
    [InlineData(new byte[] { 0xFF }, int.MinValue)]
    public void DecodesSignedValues(byte[] encoded, int expected)
    {
        int position = 0;
        Assert.True(Constants.TryCompressedInt32(encoded, ref position, out int value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 0xBF })]
    [InlineData(new byte[] { 0xC0, 0x00, 0x40 })]
    [InlineData(new byte[] { 0xF0, 0x01, 0x02, 0x03 })]
    public void TruncatedUnsignedEncodingIsRefused(byte[] encoded)
    {
        int position = 0;
        Assert.False(Constants.TryCompressedUInt32(encoded, ref position, out _));
    }

    [Theory]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 0xC0, 0x00 })]
    public void TruncatedSignedEncodingIsRefused(byte[] encoded)
    {
        int position = 0;
        Assert.False(Constants.TryCompressedInt32(encoded, ref position, out _));
    }

    [Theory]
    [InlineData(new byte[] { 0xE0, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0xF8, 0x00, 0x00, 0x00, 0x00 })]
    public void ReservedHeaderIsRefused(byte[] encoded)
    {
        int position = 0;
        Assert.False(Constants.TryCompressedUInt32(encoded, ref position, out _));
    }

    [Fact]
    public void ReadStartingAtEndOfBlobIsRefused()
    {
        int position = 1;
        Assert.False(Constants.TryCompressedUInt32(new byte[] { 0x03 }, ref position, out _));
    }

    [Fact]
    public void ReadsConstructorTable()
    {
        using var reader = new BinaryReader(new MemoryStream(new byte[] { 0x02, 0x10, 0x00, 0x00, 0x00, 0x21, 0x00, 0x00, 0x00 }));
        Assert.True(CustomAttributeAnalyzer.TryReadConstructors(reader, out uint[] constructors));
        Assert.Equal(new uint[] { 0x10, 0x21 }, constructors);
    }

    [Fact]
    public void EmptyConstructorTableIsAccepted()
    {
        using var reader = new BinaryReader(new MemoryStream(new byte[] { 0x00 }));
        Assert.True(CustomAttributeAnalyzer.TryReadConstructors(reader, out uint[] constructors));
        Assert.Empty(constructors);
    }

    [Fact]
    public void ConstructorTableOneByteShortIsRefused()
    {
        using var reader = new BinaryReader(new MemoryStream(new byte[] { 0x01, 0x10, 0x00, 0x00 }));
        Assert.False(CustomAttributeAnalyzer.TryReadConstructors(reader, out _));
    }

    [Fact]
    public void CountLargerThanBlobIsRefused()
    {
        using var reader = new BinaryReader(new MemoryStream(new byte[] { 0x7F }));
        Assert.False(CustomAttributeAnalyzer.TryReadConstructors(reader, out _));
    }

    [Fact]
    public void TruncatedHeaderIsRefused()
    {
        using var reader = new BinaryReader(new MemoryStream(new byte[] { 0x80 }));
        Assert.False(CustomAttributeAnalyzer.TryReadConstructors(reader, out _));
    }
}
