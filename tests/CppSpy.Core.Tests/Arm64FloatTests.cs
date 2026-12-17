using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64FloatTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "fmov d0, d1", 0x1E604020u },
        { "fmov s0, 1.5", 0x1E2F1000u },
        { "fmov s0, #1.5", 0x1E2F1000u },
        { "fmov d0, #1.0", 0x1E6E1000u },
        { "fmov s0, #2", 0x1E201000u },
        { "fmov w12, s0", 0x1E26000Cu },
        { "fmov d0, x1", 0x9E670020u },
        { "fmov x2, d3", 0x9E660062u },
        { "fmov s0, w1", 0x1E270020u },
        { "fadd d1, d0, d1", 0x1E612801u },
        { "fmul s0, s1, s2", 0x1E220820u },
        { "fdiv s0, s0, s1", 0x1E211800u },
        { "fmax s0, s1, s2", 0x1E224820u },
        { "fneg s0, s1", 0x1E214020u },
        { "fabs d2, d3", 0x1E60C062u },
        { "fsqrt s0, s0", 0x1E21C000u },
        { "frintm s0, s1", 0x1E254020u },
        { "fcvt d0, s8", 0x1E22C100u },
        { "fcvt s0, d0", 0x1E624000u },
        { "fcmp s0, s1", 0x1E212000u },
        { "fcmp d0, #0.0", 0x1E602008u },
        { "fcmpe d1, d2", 0x1E622030u },
        { "fccmp s0, s1, #4, ne", 0x1E211404u },
        { "fcsel s0, s1, s0, eq", 0x1E200C20u },
        { "fcsel d0, d1, d2, lt", 0x1E62BC20u },
        { "fcvtzs w0, s0", 0x1E380000u },
        { "fcvtzu x1, d2", 0x9E790041u },
        { "scvtf d0, w8", 0x1E620100u },
        { "ucvtf s0, w0", 0x1E230000u },
        { "fmadd s0, s1, s2, s3", 0x1F020C20u },
        { "fmsub d0, d1, d2, d3", 0x1F428C20u },
        { "fnmadd s0, s1, s2, s3", 0x1F220C20u },
        { "fnmsub s0, s1, s2, s3", 0x1F228C20u },
        { "fabd s0, s1, s2", 0x7EA2D420u },
        { "FADD S0, S1, S2", 0x1E222820u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x1E604020u, "fmov d0, d1" },
        { 0x1E2F1000u, "fmov s0, #1.50000000" },
        { 0x1E6E1000u, "fmov d0, #1.00000000" },
        { 0x1E26000Cu, "fmov w12, s0" },
        { 0x9E670020u, "fmov d0, x1" },
        { 0x1E612801u, "fadd d1, d0, d1" },
        { 0x1E224820u, "fmax s0, s1, s2" },
        { 0x1E214020u, "fneg s0, s1" },
        { 0x1E60C062u, "fabs d2, d3" },
        { 0x1E254020u, "frintm s0, s1" },
        { 0x1E22C100u, "fcvt d0, s8" },
        { 0x1E212000u, "fcmp s0, s1" },
        { 0x1E602008u, "fcmp d0, #0.0" },
        { 0x1E622030u, "fcmpe d1, d2" },
        { 0x1E211404u, "fccmp s0, s1, #4, ne" },
        { 0x1E200C20u, "fcsel s0, s1, s0, eq" },
        { 0x1E380000u, "fcvtzs w0, s0" },
        { 0x9E790041u, "fcvtzu x1, d2" },
        { 0x1E620100u, "scvtf d0, w8" },
        { 0x1F020C20u, "fmadd s0, s1, s2, s3" },
        { 0x1F428C20u, "fmsub d0, d1, d2, d3" },
        { 0x1F220C20u, "fnmadd s0, s1, s2, s3" },
        { 0x1F228C20u, "fnmsub s0, s1, s2, s3" },
        { 0x7EA2D420u, "fabd s0, s1, s2" },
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
    [InlineData("fmov s0, 0.1")]
    [InlineData("fmov s0, #0")]
    [InlineData("fmov d0, #1e300")]
    [InlineData("fmov d0, s1")]
    [InlineData("fmov x0, s0")]
    [InlineData("fmov s0, x0")]
    [InlineData("fmov w0, #1.0")]
    [InlineData("fadd s0, s1, d2")]
    [InlineData("fadd h0, h1, h2")]
    [InlineData("fadd s0, s1")]
    [InlineData("fcvt s0, s1")]
    [InlineData("fcvtzs w0, s0, #3")]
    [InlineData("fcvtzs sp, s0")]
    [InlineData("fcmp s0, #1.0")]
    [InlineData("fccmp s0, s1, #16, eq")]
    [InlineData("fcsel s0, s1, s2, zz")]
    [InlineData("fneg s0, d0")]
    [InlineData("fmadd s0, s1, s2, d3")]
    [InlineData("scvtf s0, sp")]
    public void RefusesAFloatFormItCannotEncode(string text)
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
