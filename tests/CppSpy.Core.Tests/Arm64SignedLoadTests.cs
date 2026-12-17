using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64SignedLoadTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "ldrsw x0, [x1]", 0xB9800020u },
        { "ldrsw x9, [x10, #0x18]", 0xB9801949u },
        { "ldrsw x0, [x1], #8", 0xB8808420u },
        { "ldrsw x0, [x1, #8]!", 0xB8808C20u },
        { "ldursw x0, [x1, #-4]", 0xB89FC020u },
        { "ldrsw x0, [x1, x2, lsl #2]", 0xB8A27820u },
        { "ldrsb w0, [x1]", 0x39C00020u },
        { "ldrsb x0, [x1]", 0x39800020u },
        { "ldrsb w0, [x1, x2]", 0x38E26820u },
        { "ldrsh w0, [x1]", 0x79C00020u },
        { "ldrsh x0, [x1, #2]", 0x79800420u },
        { "ldursh w0, [x1, #-2]", 0x78DFE020u },
        { "ldrsb w3, [sp, #-1]!", 0x38DFFFE3u },
        { "ldr x0, #0x1010", 0x58000080u },
        { "ldr w1, #0x1008", 0x18000041u },
        { "ldrsw x2, #0x1020", 0x98000102u },
        { "LDRSW X0, [X1]", 0xB9800020u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0xB9800020u, "ldrsw x0, [x1]" },
        { 0xB9801949u, "ldrsw x9, [x10, #0x18]" },
        { 0xB8808420u, "ldrsw x0, [x1], #8" },
        { 0xB8808C20u, "ldrsw x0, [x1, #8]!" },
        { 0x39C00020u, "ldrsb w0, [x1]" },
        { 0x79800420u, "ldrsh x0, [x1, #2]" },
        { 0x38E26820u, "ldrsb w0, [x1, x2]" },
        { 0x58000080u, "ldr x0, #0x1010" },
        { 0x18000041u, "ldr w1, #0x1008" },
        { 0x98000102u, "ldrsw x2, #0x1020" },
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
    [InlineData("ldrsw w0, [x1]")]
    [InlineData("ldrsw x0, [x1, #2]")]
    [InlineData("ldrsw x0, #0x1002")]
    [InlineData("ldrsw x0, #0x201000")]
    [InlineData("ldrsb x0, #0x1010")]
    [InlineData("ldrb x0, #0x1010")]
    [InlineData("str x0, #0x1010")]
    [InlineData("ldrsh x0, [x1, #-4]")]
    [InlineData("ldrsb w0, [x1, #4096]")]
    [InlineData("ldrsh w0, [x1, #8192]")]
    [InlineData("ldursw x0, [x1], #8")]
    public void RefusesASignedLoadItCannotEncode(string text)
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
