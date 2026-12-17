using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64SimdTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "mov v8.16b, v0.16b", 0x4EA01C08u },
        { "mov v0.16b, v1.16b", 0x4EA11C20u },
        { "mov v9.8b, v8.8b", 0x0EA81D09u },
        { "movi v0.2d, #0", 0x6F00E400u },
        { "movi v0.2d, #0xffffffffffffffff", 0x6F07E7E0u },
        { "movi v0.2s, #0x1", 0x0F000420u },
        { "movi v1.4s, #0x2, lsl #8", 0x4F002441u },
        { "movi v0.8b, #0xff", 0x0F07E7E0u },
        { "dup v1.2s, w21", 0x0E040EA1u },
        { "dup v1.2d, x9", 0x4E080D21u },
        { "dup v4.2s, v4.s[0]", 0x0E040484u },
        { "ins v0.s[1], v1.s[0]", 0x6E0C0420u },
        { "ins v2.s[1], w6", 0x4E0C1CC2u },
        { "faddp v0.4s, v1.4s, v2.4s", 0x6E22D420u },
        { "faddp s1, v1.2s", 0x7E30D821u },
        { "faddp d0, v0.2d", 0x7E70D800u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x4EA11C20u, "mov v0.16b, v1.16b" },
        { 0x0EA81D09u, "mov v9.8b, v8.8b" },
        { 0x6F07E7E0u, "movi v0.2d, #0xffffffffffffffff" },
        { 0x0F000420u, "movi v0.2s, #0x1" },
        { 0x4F002441u, "movi v1.4s, #0x2, lsl #8" },
        { 0x0E040EA1u, "dup v1.2s, w21" },
        { 0x4E080D21u, "dup v1.2d, x9" },
        { 0x0E040484u, "dup v4.2s, v4.s[0]" },
        { 0x6E0C0420u, "ins v0.s[1], v1.s[0]" },
        { 0x4E0C1CC2u, "ins v2.s[1], w6" },
        { 0x6E22D420u, "faddp v0.4s, v1.4s, v2.4s" },
        { 0x7E30D821u, "faddp s1, v1.2s" },
    };

    [Theory]
    [MemberData(nameof(Encodings))]
    public void AssemblesToTheArmEncoding(string text, uint expected)
    {
        var assembled = Arm64Assembler.Assemble(text, Pc);
        Assert.True(assembled.IsOk, assembled.Error);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(assembled.Value!));
    }

    [Theory]
    [MemberData(nameof(Readbacks))]
    public void CapstoneReadsTheEncodingBackAndItReassembles(uint word, string capstone)
    {
        var decoded = Arm64Disassembler.Disassemble(WordBytes(word), Pc);
        Assert.Single(decoded);
        Assert.Equal(capstone, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
        var reassembled = Arm64Assembler.Assemble(capstone, Pc);
        Assert.True(reassembled.IsOk, reassembled.Error);
        Assert.Equal(word, BinaryPrimitives.ReadUInt32LittleEndian(reassembled.Value!));
    }

    [Theory]
    [InlineData("mov v0.4s, v1.4s")]
    [InlineData("mov v0.16b, v1.8b")]
    [InlineData("movi v0.2d, #0x12")]
    [InlineData("movi v0.2s, #0x100")]
    [InlineData("movi v0.2s, #1, lsl #4")]
    [InlineData("movi v0.4h, #1, lsl #16")]
    [InlineData("movi v0.2d, #0, lsl #8")]
    [InlineData("movi d0, #0")]
    [InlineData("dup v0.2d, w0")]
    [InlineData("dup v0.4s, x0")]
    [InlineData("dup v0.2s, v1.s[4]")]
    [InlineData("dup v0.4s, v1.h[0]")]
    [InlineData("ins v0.s[4], v1.s[0]")]
    [InlineData("faddp v0.8h, v1.8h, v2.8h")]
    [InlineData("faddp s0, v0.4s")]
    public void RefusesASimdFormItCannotEncode(string text)
    {
        var assembled = Arm64Assembler.Assemble(text, Pc);
        Assert.False(assembled.IsOk);
        Assert.False(string.IsNullOrWhiteSpace(assembled.Error));
    }

    private static byte[] WordBytes(uint word)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        return bytes;
    }
}
