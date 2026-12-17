using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64BitTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "bfi w20, w8, #8, #6", 0x33181514u },
        { "bfxil w10, w8, #0, #12", 0x33002D0Au },
        { "ubfiz w0, w1, #2, #4", 0x531E0C20u },
        { "sbfiz x0, x1, #3, #5", 0x937D1020u },
        { "sxtb x0, w1", 0x93401C20u },
        { "sxth w0, w1", 0x13003C20u },
        { "uxtb w0, w1", 0x53001C20u },
        { "uxth w2, w3", 0x53003C62u },
        { "ror w0, w1, #4", 0x13811020u },
        { "ror x0, x1, #4", 0x93C11020u },
        { "extr x0, x1, x2, #3", 0x93C20C20u },
        { "ror w0, w1, w8", 0x1AC82C20u },
        { "bic w9, w3, w1", 0x0A210069u },
        { "bics xzr, x9, x8", 0xEA28013Fu },
        { "orn w0, w1, w2", 0x2A220020u },
        { "eon x0, x1, x2, lsl #4", 0xCA221020u },
        { "cinc w0, w8, eq", 0x1A881500u },
        { "cinv x10, x10, ge", 0xDA8AB14Au },
        { "cneg x0, x1, mi", 0xDA815420u },
        { "ccmp w8, #5, #2, ne", 0x7A451902u },
        { "ccmn x0, x1, #0, eq", 0xBA410000u },
        { "clz w0, w1", 0x5AC01020u },
        { "rbit x0, x1", 0xDAC00020u },
        { "rev w0, w1", 0x5AC00820u },
        { "rev x0, x1", 0xDAC00C20u },
        { "rev32 x0, x1", 0xDAC00820u },
        { "rev16 w0, w1", 0x5AC00420u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x33181514u, "bfi w20, w8, #8, #6" },
        { 0x33002D0Au, "bfxil w10, w8, #0, #0xc" },
        { 0x531E0C20u, "ubfiz w0, w1, #2, #4" },
        { 0x937D1020u, "sbfiz x0, x1, #3, #5" },
        { 0x93401C20u, "sxtb x0, w1" },
        { 0x13003C20u, "sxth w0, w1" },
        { 0x53001C20u, "uxtb w0, w1" },
        { 0x13811020u, "ror w0, w1, #4" },
        { 0x93C20C20u, "extr x0, x1, x2, #3" },
        { 0x1AC82C20u, "ror w0, w1, w8" },
        { 0x0A210069u, "bic w9, w3, w1" },
        { 0xEA28013Fu, "bics xzr, x9, x8" },
        { 0xCA221020u, "eon x0, x1, x2, lsl #4" },
        { 0x1A881500u, "cinc w0, w8, eq" },
        { 0xDA8AB14Au, "cinv x10, x10, ge" },
        { 0x7A451902u, "ccmp w8, #5, #2, ne" },
        { 0xBA410000u, "ccmn x0, x1, #0, eq" },
        { 0x5AC01020u, "clz w0, w1" },
        { 0xDAC00020u, "rbit x0, x1" },
        { 0xDAC00820u, "rev32 x0, x1" },
        { 0x5AC00420u, "rev16 w0, w1" },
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
    [InlineData("bfi w0, w1, #32, #1")]
    [InlineData("bfi w0, w1, #30, #3")]
    [InlineData("bfxil x0, x1, #60, #8")]
    [InlineData("ubfiz w0, w1, #2, #31")]
    [InlineData("bfi w0, x1, #2, #3")]
    [InlineData("sxtb x0, x1")]
    [InlineData("uxtb x0, w1")]
    [InlineData("ror w0, w1, #32")]
    [InlineData("ror x0, w1, #4")]
    [InlineData("extr w0, w1, w2, #32")]
    [InlineData("bic sp, x0, x1")]
    [InlineData("bic w0, w1, w2, ror #33")]
    [InlineData("cinc w0, w1, al")]
    [InlineData("cinc sp, x1, eq")]
    [InlineData("ccmp w0, #32, #0, eq")]
    [InlineData("ccmp w0, w1, #16, eq")]
    [InlineData("ccmp w0, x1, #0, eq")]
    [InlineData("rev32 w0, w1")]
    [InlineData("clz sp, x1")]
    [InlineData("rbit x0, w1")]
    public void RefusesABitFormItCannotEncode(string text)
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
