using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64EncoderTests
{
    private const ulong Pc = 0x1000;

    public static IEnumerable<object[]> Encodings =>
    [
        ["csel x0, x1, x2, ne", 0x9A821020u],
        ["csel w3, w4, w5, lt", 0x1A85B083u],
        ["csinc x0, x1, x2, ne", 0x9A821420u],
        ["csinv x0, x1, x2, eq", 0xDA820020u],
        ["csneg x0, x1, x2, mi", 0xDA824420u],
        ["cset x0, ne", 0x9A9F07E0u],
        ["cset w0, eq", 0x1A9F17E0u],
        ["cset x0, hs", 0x9A9F37E0u],
        ["cset x0, ls", 0x9A9F87E0u],
        ["csetm x0, ne", 0xDA9F03E0u],
        ["mul x0, x1, x2", 0x9B027C20u],
        ["mul w0, w1, w2", 0x1B027C20u],
        ["madd x0, x1, x2, x3", 0x9B020C20u],
        ["msub x0, x1, x2, x3", 0x9B028C20u],
        ["udiv w0, w1, w2", 0x1AC20820u],
        ["udiv x0, x1, x2", 0x9AC20820u],
        ["sdiv x0, x1, x2", 0x9AC20C20u],
        ["lsl x0, x1, x2", 0x9AC22020u],
        ["lsr x0, x0, x2", 0x9AC22400u],
        ["asr x0, x1, x2", 0x9AC22820u],
        ["lsl x0, x1, #0x20", 0xD3607C20u],
        ["lsr x0, x1, #0x20", 0xD360FC20u],
        ["lsr x0, x1, #0", 0xD340FC20u],
        ["asr x0, x1, #3", 0x9343FC20u],
        ["lsl w0, w1, #4", 0x531C6C20u],
        ["lsr w0, w1, #4", 0x53047C20u],
        ["ubfx x0, x1, #0x3d, #2", 0xD37DF820u],
        ["ubfx w0, w1, #3, #5", 0x53031C20u],
        ["sbfx x0, x1, #8, #0x10", 0x93485C20u],
        ["sxtw x0, w1", 0x93407C20u],
        ["neg x0, x1", 0xCB0103E0u],
        ["neg w2, w3", 0x4B0303E2u],
        ["mvn x0, x2", 0xAA2203E0u],
        ["mvn x0, x0", 0xAA2003E0u],
        ["tst x1, x2", 0xEA02003Fu],
        ["tst w1, w2", 0x6A02003Fu],
        ["b.hs #0x1010", 0x54000082u],
        ["b.lo #0x1010", 0x54000083u],
    ];

    [Theory]
    [MemberData(nameof(Encodings))]
    public void AssemblesToTheArmEncoding(string text, uint expected)
    {
        var assembled = Arm64Assembler.Assemble(text, Pc);
        Assert.True(assembled.IsOk, assembled.Error);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(assembled.Value));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void CapstoneReadsTheEncodingBackAsTheSameText(string text, uint word)
    {
        var decoded = Arm64Disassembler.Disassemble(WordBytes(word), Pc);
        Assert.Single(decoded);
        Assert.Equal(text, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void ListingShowsTheTextInsteadOfAnInstWord(string text, uint word)
    {
        Assert.Equal(text, Arm64Body.Listing(WordBytes(word), Pc));
    }

    [Theory]
    [InlineData("csel x0, x1, x2, zz")]
    [InlineData("b.zz #0x1010")]
    [InlineData("lsl x0, x1, #64")]
    [InlineData("lsl w0, w1, #32")]
    [InlineData("mul x0, x1, w2")]
    [InlineData("ubfx x0, x1, #60, #8")]
    [InlineData("sxtw w0, w1")]
    [InlineData("cset x0")]
    public void RefusesAnEncodingTheArmCannotHold(string text)
    {
        Assert.False(Arm64Assembler.Assemble(text, Pc).IsOk);
    }

    private static byte[] WordBytes(uint word)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        return bytes;
    }
}
