using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64VectorTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "fadd v0.4s, v1.4s, v2.4s", 0x4E22D420u },
        { "fsub v1.2s, v1.2s, v2.2s", 0x0EA2D421u },
        { "fmul v0.4s, v1.4s, v2.4s", 0x6E22DC20u },
        { "fdiv v0.2d, v1.2d, v2.2d", 0x6E62FC20u },
        { "fmla v3.2d, v4.2d, v5.2d", 0x4E65CC83u },
        { "fmls v0.2s, v1.2s, v2.2s", 0x0EA2CC20u },
        { "fcmgt v3.2s, v0.2s, v3.2s", 0x2EA3E403u },
        { "fcmeq v1.4s, v0.4s, v1.4s", 0x4E21E401u },
        { "fabd v0.2d, v1.2d, v2.2d", 0x6EE2D420u },
        { "add v0.2s, v0.2s, v1.2s", 0x0EA18400u },
        { "sub v2.4s, v3.4s, v4.4s", 0x6EA48462u },
        { "and v0.16b, v0.16b, v1.16b", 0x4E211C00u },
        { "orr v0.16b, v1.16b, v0.16b", 0x4EA01C20u },
        { "eor v1.8b, v2.8b, v3.8b", 0x2E231C41u },
        { "bsl v3.8b, v4.8b, v0.8b", 0x2E601C83u },
        { "bit v0.16b, v1.16b, v2.16b", 0x6EA21C20u },
        { "fneg v0.2s, v0.2s", 0x2EA0F800u },
        { "fabs v0.2s, v2.2s", 0x0EA0F840u },
        { "scvtf v0.4s, v1.4s", 0x4E21D820u },
        { "fcvtzs v0.2d, v1.2d", 0x4EE1B820u },
        { "fmov v0.2s, #1.0", 0x0F03F600u },
        { "fmov v0.4s, #1.0", 0x4F03F600u },
        { "fmov v0.2d, #1.0", 0x6F03F600u },
        { "fmul v0.4s, v1.4s, v2.s[1]", 0x4FA29020u },
        { "fmla v0.2d, v1.2d, v2.d[1]", 0x4FC21820u },
        { "zip1 v0.4s, v1.4s, v2.4s", 0x4E823820u },
        { "uzp1 v0.4s, v0.4s, v1.4s", 0x4E811800u },
        { "trn2 v2.2d, v3.2d, v4.2d", 0x4EC46862u },
        { "ext v0.16b, v1.16b, v2.16b, #8", 0x6E024020u },
        { "xtn v2.2s, v0.2d", 0x0EA12802u },
        { "xtn2 v0.16b, v1.8h", 0x4E212820u },
        { "mov s3, v2.s[1]", 0x5E0C0443u },
        { "umov w10, v19.b[0]", 0x0E013E6Au },
        { "movi d0, #0", 0x2F00E400u },
        { "mvni v2.2s, #0x80, lsl #16", 0x2F044402u },
        { "mvni v0.2s, #0x7f, msl #16", 0x2F03D7E0u },
        { "negs w19, w19", 0x6B1303F3u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x4E22D420u, "fadd v0.4s, v1.4s, v2.4s" },
        { 0x6E22DC20u, "fmul v0.4s, v1.4s, v2.4s" },
        { 0x4E65CC83u, "fmla v3.2d, v4.2d, v5.2d" },
        { 0x0EA18400u, "add v0.2s, v0.2s, v1.2s" },
        { 0x4E211C00u, "and v0.16b, v0.16b, v1.16b" },
        { 0x2E601C83u, "bsl v3.8b, v4.8b, v0.8b" },
        { 0x2EA0F800u, "fneg v0.2s, v0.2s" },
        { 0x4E21D820u, "scvtf v0.4s, v1.4s" },
        { 0x0F03F600u, "fmov v0.2s, #1.00000000" },
        { 0x4FA29020u, "fmul v0.4s, v1.4s, v2.s[1]" },
        { 0x4E823820u, "zip1 v0.4s, v1.4s, v2.4s" },
        { 0x6E024020u, "ext v0.16b, v1.16b, v2.16b, #8" },
        { 0x0EA12802u, "xtn v2.2s, v0.2d" },
        { 0x5E0C0443u, "mov s3, v2.s[1]" },
        { 0x0E013E6Au, "umov w10, v19.b[0]" },
        { 0x2F00E400u, "movi d0, #0000000000000000" },
        { 0x6B1303F3u, "negs w19, w19" },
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
    [InlineData("fadd v0.2s, v1.2s, v2.4s")]
    [InlineData("fadd v0.8b, v1.8b, v2.8b")]
    [InlineData("fadd v0.1d, v1.1d, v2.1d")]
    [InlineData("fmul v0.4s, v1.4s, v2.s[4]")]
    [InlineData("fmul v0.4s, v1.4s, v17.s[0]")]
    [InlineData("fmul v0.2d, v1.2d, v2.s[0]")]
    [InlineData("fmla v0.2s, v1.2s, v2.2d")]
    [InlineData("and v0.4s, v1.4s, v2.4s")]
    [InlineData("bsl v0.4s, v1.4s, v2.4s")]
    [InlineData("ext v0.8h, v1.8h, v2.8h, #1")]
    [InlineData("ext v0.8b, v1.8b, v2.8b, #8")]
    [InlineData("xtn v0.16b, v1.8h")]
    [InlineData("xtn2 v0.8b, v1.8h")]
    [InlineData("xtn v0.8b, v1.4h")]
    [InlineData("zip1 v0.1d, v1.1d, v2.1d")]
    [InlineData("fmov v0.8b, #1.0")]
    [InlineData("fmov v0.2d, v1.2d")]
    [InlineData("movi v0.2d, #0x12")]
    [InlineData("mvni v0.2d, #0")]
    [InlineData("mvni v0.8b, #1")]
    [InlineData("umov x0, v1.s[0]")]
    [InlineData("umov w0, v1.d[0]")]
    [InlineData("mov s0, v1.d[0]")]
    [InlineData("fabs v0.8b, v1.8b")]
    [InlineData("scvtf v0.8h, v1.8h")]
    [InlineData("add v0.1d, v1.1d, v2.1d")]
    [InlineData("negs sp, x1")]
    public void RefusesAVectorFormItCannotEncode(string text)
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
