using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64FpMemoryTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "ldr s0, [x0, #0x18]", 0xBD401800u },
        { "str s0, [x0, #24]", 0xBD001800u },
        { "ldr d0, [x8, #0xe60]", 0xFD473100u },
        { "str d0, [x19, #0x58]", 0xFD002E60u },
        { "ldr q0, [sp, #0x50]", 0x3DC017E0u },
        { "stur q0, [x24, #0x58]", 0x3C858300u },
        { "ldur s0, [x29, #-4]", 0xBC5FC3A0u },
        { "ldr h1, [x2]", 0x7D400041u },
        { "str b3, [x4, #7]", 0x3D001C83u },
        { "ldr s1, [x2, x3, lsl #2]", 0xBC637841u },
        { "ldr d0, #0x1010", 0x5C000080u },
        { "ldr s0, #0x1010", 0x1C000080u },
        { "ldr q1, #0x1020", 0x9C000101u },
        { "stp q0, q1, [sp]", 0xAD0007E0u },
        { "ldp d0, d1, [sp, #16]", 0x6D4107E0u },
        { "stp s0, s1, [sp], #8", 0x2C8107E0u },
        { "ldpsw x0, x1, [sp]", 0x694007E0u },
        { "LDR S0, [X0, #0X18]", 0xBD401800u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0xBD401800u, "ldr s0, [x0, #0x18]" },
        { 0xFD473100u, "ldr d0, [x8, #0xe60]" },
        { 0x3DC017E0u, "ldr q0, [sp, #0x50]" },
        { 0x3C858300u, "stur q0, [x24, #0x58]" },
        { 0xBC5FC3A0u, "ldur s0, [x29, #-4]" },
        { 0x7D400041u, "ldr h1, [x2]" },
        { 0x3D001C83u, "str b3, [x4, #7]" },
        { 0xBC637841u, "ldr s1, [x2, x3, lsl #2]" },
        { 0x5C000080u, "ldr d0, #0x1010" },
        { 0x6D4107E0u, "ldp d0, d1, [sp, #0x10]" },
        { 0x2C8107E0u, "stp s0, s1, [sp], #8" },
        { 0xAD0007E0u, "stp q0, q1, [sp]" },
        { 0x694007E0u, "ldpsw x0, x1, [sp]" },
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
    [InlineData("ldrb s0, [x1]")]
    [InlineData("ldrsw s0, [x1]")]
    [InlineData("ldr s0, [x1, #2]")]
    [InlineData("ldr q0, [x1, #8]")]
    [InlineData("ldr h0, #0x1010")]
    [InlineData("ldr b0, #0x1010")]
    [InlineData("ldr s0, [x1, w2]")]
    [InlineData("ldr s0, [x1, x2, lsl #3]")]
    [InlineData("ldr s0, [x1], x2")]
    [InlineData("ldur s0, [x1], #4")]
    [InlineData("ldp s0, d1, [sp]")]
    [InlineData("ldp q0, q1, [sp, #8]")]
    [InlineData("stp q0, q1, [sp, #1024]")]
    [InlineData("ldp d0, d1, [sp], #4")]
    [InlineData("ldpsw w0, w1, [sp]")]
    [InlineData("stp s0, s1, [sp, #4], #8")]
    [InlineData("ldr v0, [x1]")]
    public void RefusesAFpFormItCannotEncode(string text)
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
