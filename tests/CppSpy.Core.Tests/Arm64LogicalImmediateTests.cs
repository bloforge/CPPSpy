using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64LogicalImmediateTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x12000000u, "and w0, w0, #1" },
        { 0x92407C20u, "and x0, x1, #0xffffffff" },
        { 0xB200F3E0u, "orr x0, xzr, #0x5555555555555555" },
        { 0x3200F3E0u, "orr w0, wzr, #0x55555555" },
        { 0x52196101u, "eor w1, w8, #0xffffff80" },
        { 0x72001829u, "ands w9, w1, #0x7f" },
        { 0x7200001Fu, "tst w0, #1" },
        { 0xF241005Fu, "tst x2, #0x8000000000000000" },
        { 0x927C6C1Fu, "and sp, x0, #0xfffffff0" },
    };

    public static TheoryData<string, uint> Encodings => new()
    {
        { "and w0, w0, #1", 0x12000000u },
        { "and x0, x1, #0xffffffff", 0x92407C20u },
        { "and x0, x1, 0xffffffff", 0x92407C20u },
        { "AND X0, X1, #0XFFFFFFFF", 0x92407C20u },
        { "orr x0, xzr, #0x5555555555555555", 0xB200F3E0u },
        { "mov x0, #0x5555555555555555", 0xB200F3E0u },
        { "mov w0, #0x55555555", 0x3200F3E0u },
        { "eor w1, w8, #0xffffff80", 0x52196101u },
        { "ands w9, w1, #0x7f", 0x72001829u },
        { "tst w0, #1", 0x7200001Fu },
        { "tst x2, #0x8000000000000000", 0xF241005Fu },
        { "and sp, x0, #0xfffffff0", 0x927C6C1Fu },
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
    public void CapstoneReadsTheEncodingBackAsTheSameText(uint word, string capstone)
    {
        var decoded = Arm64Disassembler.Disassemble(WordBytes(word), Pc);
        Assert.Single(decoded);
        Assert.Equal(capstone, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
    }

    [Theory]
    [MemberData(nameof(Readbacks))]
    public void AssemblingTheCapstoneTextGivesTheSameWord(uint word, string capstone)
    {
        var reassembled = Arm64Assembler.Assemble(capstone, Pc);
        Assert.True(reassembled.IsOk, reassembled.Error);
        Assert.Equal(word, BinaryPrimitives.ReadUInt32LittleEndian(reassembled.Value!));
    }

    [Theory]
    [InlineData("and w0, w0, #0")]
    [InlineData("and w0, w0, #0xffffffff")]
    [InlineData("and w0, w0, #0x12345")]
    [InlineData("and w0, w0, #0x100000000")]
    [InlineData("and w0, w0, #-2147483649")]
    [InlineData("and x0, sp, #1")]
    [InlineData("orr x0, sp, #1")]
    [InlineData("ands sp, x0, #1")]
    [InlineData("and w0, x1, #1")]
    [InlineData("mov w0, #0x12345678")]
    [InlineData("mov sp, #1")]
    public void RefusesAnImmediateTheArmCannotHold(string text)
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
