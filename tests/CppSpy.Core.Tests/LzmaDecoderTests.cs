using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class LzmaDecoderTests
{
    private const string HelloStream =
        "5d0000800000341949ee8de9148a6aa5d6bc1ac5e96783ffffd1c70000";

    private const string PatternStream =
        "5d0000800000058cec01e325a53a13071ab7662a55bf6e00404d043f6f4a69eaf4d8fa14f3aa780c71a61dbca416795b"
            + "ca8264c1370f37daaa2c087f247955066943d0e54c670745e75099e46824af62435fceed494b0aa60f20366708e09146"
            + "049a68aa5f559f7bc70e1df6da5849bc5dbeda31226fddf68a649d8cd47fbb205e919b579a37d3a3fc982d4334d8c528"
            + "cd12628e2291587a666e4e21ec7299a847b684503443a902ec8c3610c5ea1653179a3b72829fd695e3b05c16d89b7f75"
            + "1f0676eadc659c3633faeb78a41856c29d76fd426c7e5f5527553cc86e8b5182f2110c4881f966a76190d78b2c6b32d2"
            + "fd65a672d528e70a7d1403cbe39faffffff9c09800";

    private const string LiteralStateStream =
        "1300008000003a1ad9d474350f588d13cc5dc0102142ef923ffb8326d12a82a5ad5179b0cf5e99e1d15a793b873569cd"
            + "6bd4fdef1ab58e3ba36bfffe5ec800";

    private static byte[] Hello() => "hello lzma hello lzma hello lzma"u8.ToArray();

    private static byte[] Pattern() =>
        Enumerable.Range(0, 300).Select(i => (byte)((i * 37 + 11) % 251))
            .Concat(Enumerable.Repeat("abcabcabc"u8.ToArray(), 40).SelectMany(x => x))
            .ToArray();

    private static byte[] LiteralState() =>
        Enumerable.Repeat("the quick brown fox jumps over the lazy dog. "u8.ToArray(), 12).SelectMany(x => x).ToArray();

    [Fact]
    public void DecodesReferenceStreamWithShortMatches() =>
        Assert.Equal(Hello(), LzmaDecoder.Decompress(Convert.FromHexString(HelloStream), 32));

    [Fact]
    public void DecodesReferenceStreamWithDistanceCodes() =>
        Assert.Equal(Pattern(), LzmaDecoder.Decompress(Convert.FromHexString(PatternStream), 660));

    [Fact]
    public void DecodesStreamWithNonDefaultLiteralAndPositionBits() =>
        Assert.Equal(LiteralState(), LzmaDecoder.Decompress(Convert.FromHexString(LiteralStateStream), 540));

    [Fact]
    public void TruncatedStreamIsRefused()
    {
        byte[] stream = Convert.FromHexString(PatternStream);
        Assert.Throws<AssetFormatException>(() => LzmaDecoder.Decompress(stream[..(stream.Length / 2)], 660));
    }

    [Fact]
    public void HeaderShorterThanFiveBytesIsRefused() =>
        Assert.Throws<AssetFormatException>(() => LzmaDecoder.Decompress(new byte[] { 0x5D, 0, 0 }, 4));

    [Fact]
    public void PropertyByteOutOfRangeIsRefused()
    {
        byte[] stream = Convert.FromHexString(HelloStream);
        stream[0] = 225;
        Assert.Throws<AssetFormatException>(() => LzmaDecoder.Decompress(stream, 32));
    }

    [Fact]
    public void RangeCoderMustStartWithZero()
    {
        byte[] stream = Convert.FromHexString(HelloStream);
        stream[5] = 1;
        Assert.Throws<AssetFormatException>(() => LzmaDecoder.Decompress(stream, 32));
    }

    [Fact]
    public void NegativeSizeIsRefused() =>
        Assert.Throws<AssetFormatException>(() => LzmaDecoder.Decompress(Convert.FromHexString(HelloStream), -1));

    [Fact]
    public void EmptyOutputNeedsNoStream() =>
        Assert.Empty(LzmaDecoder.Decompress(new byte[] { 0x5D, 0, 0, 0x80, 0 }, 0));
}
