using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64ArithmeticTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "add x0, x1, w2, sxtw #2", 0x8B22C820u },
        { "add x0, x24, w20, sxtw #1", 0x8B34C700u },
        { "adds x0, x21, w20, sxtw", 0xAB34C2A0u },
        { "add sp, sp, x8", 0x8B2863FFu },
        { "add x0, sp, w1, uxtw", 0x8B2143E0u },
        { "cmp w8, w21, uxth", 0x6B35211Fu },
        { "cmp x8, w12, sxtw", 0xEB2CC11Fu },
        { "cmp sp, #16", 0xF10043FFu },
        { "add x0, x1, #0x1000", 0x91400420u },
        { "add x0, x1, #1, lsl #12", 0x91400420u },
        { "sub x0, x1, #0x2000", 0xD1400820u },
        { "add x0, x1, #0xfff000", 0x917FFC20u },
        { "add w0, w1, w2, lsl #31", 0x0B027C20u },
        { "add x0, x1, x2, lsl #63", 0x8B02FC20u },
        { "adds w0, w1, w2, asr #5", 0x2B821420u },
        { "sub x0, x1, x2, lsr #3", 0xCB420C20u },
        { "ADD X0, X1, #0X10", 0x91004020u },
        { "add x0, x1, 16", 0x91004020u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x91400420u, "add x0, x1, #1, lsl #12" },
        { 0x8B22C820u, "add x0, x1, w2, sxtw #2" },
        { 0x8B2863FFu, "add sp, sp, x8" },
        { 0x6B35211Fu, "cmp w8, w21, uxth" },
        { 0xEB2CC11Fu, "cmp x8, w12, sxtw" },
        { 0xF10043FFu, "cmp sp, #0x10" },
        { 0x8B2143E0u, "add x0, sp, w1, uxtw" },
        { 0xAB34C2A0u, "adds x0, x21, w20, sxtw" },
        { 0x0B027C20u, "add w0, w1, w2, lsl #31" },
        { 0x2B821420u, "adds w0, w1, w2, asr #5" },
        { 0xCB420C20u, "sub x0, x1, x2, lsr #3" },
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
    [InlineData("add w0, w1, x2, sxtw")]
    [InlineData("cmn w1, x1, sxtx")]
    [InlineData("adds w2, w3, x22, sxtx")]
    [InlineData("sub w0, w1, x2, uxtx")]
    [InlineData("add x0, sp, w1")]
    [InlineData("add x0, x1, x2, sxtw #5")]
    [InlineData("add x0, x1, x2, uxtx #5")]
    [InlineData("add x0, x1, x2, ror #3")]
    [InlineData("adds sp, x0, #1")]
    [InlineData("adds sp, x0, x1")]
    [InlineData("add x0, x1, sp")]
    [InlineData("add w0, w1, w2, lsl #32")]
    [InlineData("add x0, x1, w2, lsl #3")]
    [InlineData("sub w0, w1, w2, uxtx")]
    [InlineData("cmp x0, x1, lsl #64")]
    [InlineData("add x0, x1, #0x1001")]
    [InlineData("add x0, x1, #4096, lsl #12")]
    [InlineData("add x0, x1, #0x1000000")]
    [InlineData("add w0, w1, #0x1000000")]
    [InlineData("add x0, x1, #1, lsr #12")]
    [InlineData("add x0, w1, #1")]
    [InlineData("cmp w0, x1")]
    public void RefusesAnArithmeticFormItCannotEncode(string text)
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
