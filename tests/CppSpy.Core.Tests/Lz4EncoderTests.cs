using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class Lz4EncoderTests
{
    [Fact]
    public void RepeatedFourByteUnitIsOneLiteralRunAndOneMatch()
    {
        var input = Bytes("abcdabcdabcdabcd");

        var packed = Lz4Encoder.Compress(input);

        Assert.Equal(new byte[] { 0x43, 0x61, 0x62, 0x63, 0x64, 0x04, 0x00, 0x50, 0x64, 0x61, 0x62, 0x63, 0x64 }, packed);
        Assert.Equal(input, Lz4Decoder.Decompress(packed, input.Length));
    }

    [Fact]
    public void LongRunOfZerosUsesLengthExtensionBytes()
    {
        var input = new byte[300];

        var packed = Lz4Encoder.Compress(input);

        Assert.Equal(new byte[] { 0x1F, 0x00, 0x01, 0x00, 0xFF, 0x14, 0x50, 0x00, 0x00, 0x00, 0x00, 0x00 }, packed);
        Assert.Equal(input, Lz4Decoder.Decompress(packed, input.Length));
    }

    [Fact]
    public void EmptyInputIsOneEmptySequence()
    {
        var packed = Lz4Encoder.Compress([]);

        Assert.Equal(new byte[] { 0x00 }, packed);
        Assert.Empty(Lz4Decoder.Decompress(packed, 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(13)]
    [InlineData(100)]
    [InlineData(4097)]
    [InlineData(131072)]
    public void RandomAndRepetitiveDataRoundTrips(int length)
    {
        var random = new Random(length);
        var input = new byte[length];
        for (int i = 0; i < length; i++) input[i] = i % 3 == 0 ? (byte)random.Next(256) : (byte)(i % 7);

        var packed = Lz4Encoder.Compress(input);

        Assert.Equal(input, Lz4Decoder.Decompress(packed, length));
    }

    [Fact]
    public void IncompressibleDataStillDecodes()
    {
        var input = new byte[70000];
        new Random(9).NextBytes(input);

        var packed = Lz4Encoder.Compress(input);

        Assert.Equal(input, Lz4Decoder.Decompress(packed, input.Length));
    }
}
