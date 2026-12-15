using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class BytePatternTests
{
    private const ulong Base = 0x100000;

    private static BinaryImage Image(uint[] words)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[] { new Section(".text", Base, 0, (ulong)raw.Length, "PROGBITS", "AX") },
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
        };
    }

    [Theory]
    [InlineData("1F 20 03 D5 ?? ?? ?? 94", "1F 20 03 D5 ?? ?? ?? 94")]
    [InlineData("1f2003d5 ? 94", "1F 20 03 D5 ?? 94")]
    [InlineData("  ?? AA  ", "?? AA")]
    public void ParsesGoodText(string text, string expected)
    {
        var result = BytePattern.Parse(text);

        Assert.True(result.IsOk);
        Assert.Equal(expected, result.Value!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?? ??")]
    [InlineData("1F 2")]
    [InlineData("ZZ 20")]
    [InlineData("1F ??? 20")]
    public void RejectsBadText(string text)
    {
        Assert.False(BytePattern.Parse(text).IsOk);
    }

    [Fact]
    public void FindsEveryMatchWithWildcards()
    {
        byte[] data = { 0x00, 0xAA, 0x11, 0xBB, 0xAA, 0x22, 0xBB, 0xAA, 0x33, 0xCC, 0xAA };
        var pattern = BytePattern.Parse("AA ?? BB").Value!;

        Assert.Equal(new[] { 1, 4 }, pattern.FindAll(data));
    }

    [Fact]
    public void FindsMatchWithLeadingWildcard()
    {
        byte[] data = { 0xAA, 0x01, 0x02, 0x01, 0x02 };
        var pattern = BytePattern.Parse("?? 01 02").Value!;

        Assert.Equal(new[] { 0, 2 }, pattern.FindAll(data));
    }

    [Fact]
    public void SignatureMatchesOnceAndWildcardsCallTarget()
    {
        uint[] prologue = { 0xA9BF7BFD, 0x910003FD, 0x94000010, 0xD2800020, 0x94000020, 0xA8C17BFD, 0xD65F03C0 };
        uint[] other = { 0xA9BF7BFD, 0x910003FD, 0x94000030, 0xD2800040, 0x94000020, 0xA8C17BFD, 0xD65F03C0 };
        var words = new List<uint>();
        words.AddRange(other);
        words.AddRange(prologue);
        words.AddRange(other);
        words.AddRange(Enumerable.Repeat(0xD503201Fu, 16));
        var image = Image(words.ToArray());
        ulong address = Base + (ulong)other.Length * 4;

        var signature = SignatureMaker.Create(image, address);

        Assert.True(signature.IsOk, signature.Error);
        Assert.StartsWith("FD 7B BF A9 FD 03 00 91 ?? ?? ?? ?? 20 00 80 D2", signature.Value);
        var pattern = BytePattern.Parse(signature.Value!).Value!;
        Assert.Equal(new[] { address }, pattern.FindIn(image));
    }

    [Fact]
    public void SignatureWildcardsAdrpAndFollowingAdd()
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0xB0001228);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 0x91123508);

        var isFixed = SignatureMaker.Mask(bytes, Base);

        Assert.Equal(new[] { false, false, false, false, true, false, false, true }, isFixed);
    }

    [Fact]
    public void SignatureFailsOutsideCode()
    {
        Assert.False(SignatureMaker.Create(Image(new uint[] { 0xD65F03C0 }), 0x5000).IsOk);
    }
}
