using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64SystemTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "dmb ish", 0xD5033BBFu },
        { "dmb ishld", 0xD50339BFu },
        { "dsb sy", 0xD5033F9Fu },
        { "isb", 0xD5033FDFu },
        { "hint #0", 0xD503201Fu },
        { "hint #34", 0xD503245Fu },
        { "paciasp", 0xD503233Fu },
        { "autiasp", 0xD50323BFu },
        { "pacibsp", 0xD503237Fu },
        { "autibsp", 0xD50323FFu },
        { "bti", 0xD503241Fu },
        { "bti c", 0xD503245Fu },
        { "udf #0", 0x00000000u },
        { "udf #0x1234", 0x00001234u },
        { "mrs x0, tpidr_el0", 0xD53BD040u },
        { "mrs x21, tpidr_el0", 0xD53BD055u },
        { "mrs x0, nzcv", 0xD53B4200u },
        { "msr nzcv, x0", 0xD51B4200u },
        { "msr fpcr, x1", 0xD51B4401u },
        { "MRS X0, TPIDR_EL0", 0xD53BD040u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0xD5033BBFu, "dmb ish" },
        { 0xD5033F9Fu, "dsb sy" },
        { 0xD503233Fu, "hint #0x19" },
        { 0xD50323BFu, "hint #0x1d" },
        { 0xD53BD040u, "mrs x0, tpidr_el0" },
        { 0xD51B4200u, "msr nzcv, x0" },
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
    [InlineData("dmb foo")]
    [InlineData("dmb ish, sy")]
    [InlineData("isb ish")]
    [InlineData("hint #128")]
    [InlineData("bti x")]
    [InlineData("paciasp x0")]
    [InlineData("udf #65536")]
    [InlineData("mrs sp, tpidr_el0")]
    [InlineData("mrs w0, tpidr_el0")]
    [InlineData("mrs x0, foo_el9")]
    [InlineData("msr tpidr_el0, sp")]
    public void RefusesASystemFormItCannotEncode(string text)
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
