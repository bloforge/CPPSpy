using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64LoadStoreIndexTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "ldr x0, [x1, x2, lsl #3]", 0xF8627820u },
        { "ldr x0, [x1, x2]", 0xF8626820u },
        { "ldr x0, [x1, x2, lsl #0]", 0xF8626820u },
        { "str x0, [x1, x2]", 0xF8226820u },
        { "ldr x0, [x8, w1, sxtw #3]", 0xF861D900u },
        { "ldr w0, [x1, w2, sxtw]", 0xB862C820u },
        { "ldr w0, [x1, x2, lsl #2]", 0xB8627820u },
        { "str w0, [x1, w2, uxtw]", 0xB8224820u },
        { "ldrb w0, [x1, x2]", 0x38626820u },
        { "ldrb w0, [x1, x2, lsl #0]", 0x38627820u },
        { "ldrh w3, [x4, w5, uxtw #1]", 0x78655883u },
        { "ldr x1, [x2, x3, sxtx #3]", 0xF863F841u },
        { "ldr x0, [sp, x1, lsl #3]", 0xF8617BE0u },
        { "LDR X0, [X1, X2, LSL #3]", 0xF8627820u },
        { "ldr x0, [x1, x2, uxtx #3]", 0xF8627820u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0xF8627820u, "ldr x0, [x1, x2, lsl #3]" },
        { 0xF8226820u, "str x0, [x1, x2]" },
        { 0xF861D900u, "ldr x0, [x8, w1, sxtw #3]" },
        { 0xB862C820u, "ldr w0, [x1, w2, sxtw]" },
        { 0xB8224820u, "str w0, [x1, w2, uxtw]" },
        { 0x78655883u, "ldrh w3, [x4, w5, uxtw #1]" },
        { 0xF863F841u, "ldr x1, [x2, x3, sxtx #3]" },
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
    [InlineData("ldr x0, [x1, w2]")]
    [InlineData("ldr x0, [x1, x2, uxtw #3]")]
    [InlineData("ldr x0, [x1, x2, sxtw #3]")]
    [InlineData("ldr x0, [x1, w2, lsl #3]")]
    [InlineData("ldr x0, [x1, x2, lsl #2]")]
    [InlineData("ldr x0, [x1, x2, lsl #4]")]
    [InlineData("ldrb w0, [x1, x2, lsl #3]")]
    [InlineData("ldr w0, [x1, x2, lsl #3]")]
    [InlineData("ldur x0, [x1, x2]")]
    [InlineData("ldr x0, [x1, x2], #8")]
    [InlineData("ldr x0, [x1, x2]!")]
    [InlineData("ldr x0, [wsp, x1]")]
    [InlineData("ldr sp, [x1, x2]")]
    [InlineData("ldr x0, [x1, sp]")]
    [InlineData("ldr x0, [x1, x2, rol #3]")]
    public void RefusesAnIndexedFormItCannotEncode(string text)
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
