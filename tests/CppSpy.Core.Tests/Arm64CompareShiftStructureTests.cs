using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64CompareShiftStructureTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "cmeq v0.16b, v1.16b, v2.16b", 0x6E228C20u },
        { "cmgt v3.4s, v4.4s, v5.4s", 0x4EA53483u },
        { "cmtst v0.8b, v1.8b, v2.8b", 0x0E228C20u },
        { "sshl v0.2d, v1.2d, v2.2d", 0x4EE24420u },
        { "cmge v0.8h, v0.8h, #0", 0x6E608800u },
        { "cmeq v1.4s, v2.4s, #0", 0x4EA09841u },
        { "cmlt v0.2s, v0.2s, #0", 0x0EA0A800u },
        { "cmle v0.2d, v3.2d, #0", 0x6EE09860u },
        { "shl v0.4s, v1.4s, #3", 0x4F235420u },
        { "sshr v0.2d, v1.2d, #1", 0x4F7F0420u },
        { "ushr v0.8b, v1.8b, #8", 0x2F080420u },
        { "shl v2.8h, v3.8h, #15", 0x4F1F5462u },
        { "rev64 v0.4s, v1.4s", 0x4EA00820u },
        { "rev64 v2.8b, v3.8b", 0x0E200862u },
        { "cnt v0.16b, v1.16b", 0x4E205820u },
        { "cnt v4.8b, v5.8b", 0x0E2058A4u },
        { "uaddlv h0, v1.8b", 0x2E303820u },
        { "uaddlv h0, v0.16b", 0x6E303800u },
        { "uaddlv s2, v3.4h", 0x2E703862u },
        { "uaddlv d1, v4.4s", 0x6EB03881u },
        { "scvtf d0, d1", 0x5E61D820u },
        { "scvtf s0, s1", 0x5E21D820u },
        { "ucvtf d2, d3", 0x7E61D862u },
        { "ld1 {v0.16b}, [x0]", 0x4C407000u },
        { "ld1 {v0.16b, v1.16b}, [x0]", 0x4C40A000u },
        { "ld1 {v0.8b, v1.8b, v2.8b, v3.8b}, [x0]", 0x0C402000u },
        { "ld1 {v0.1d}, [x0]", 0x0C407C00u },
        { "st1 {v2.8h, v3.8h, v4.8h}, [sp]", 0x4C0067E2u },
        { "ld1 {v0.4s}, [x1], #16", 0x4CDF7820u },
        { "fneg s0, s1", 0x1E214020u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x6E228C20u, "cmeq v0.16b, v1.16b, v2.16b" },
        { 0x4EE24420u, "sshl v0.2d, v1.2d, v2.2d" },
        { 0x4F235420u, "shl v0.4s, v1.4s, #3" },
        { 0x4EA00820u, "rev64 v0.4s, v1.4s" },
        { 0x4E205820u, "cnt v0.16b, v1.16b" },
        { 0x2E303820u, "uaddlv h0, v1.8b" },
        { 0x5E61D820u, "scvtf d0, d1" },
        { 0x4C40A000u, "ld1 {v0.16b, v1.16b}, [x0]" },
        { 0x4CDF7820u, "ld1 {v0.4s}, [x1], #0x10" },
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
    [InlineData("ld1 {v0.16b, v2.16b}, [x0]")]
    [InlineData("ld1 {v0.16b}, [w0]")]
    [InlineData("ld1 {v0.16b}, [x0], #8")]
    [InlineData("ld1 {v0.16b, v1.8b}, [x0]")]
    [InlineData("ld1 {v0.16b, v1.16b, v2.16b, v3.16b, v4.16b}, [x0]")]
    [InlineData("rev64 v0.2d, v1.2d")]
    [InlineData("cnt v0.4h, v1.4h")]
    [InlineData("uaddlv s0, v1.8b")]
    [InlineData("uaddlv d0, v1.2d")]
    [InlineData("shl v0.4s, v1.4s, #32")]
    [InlineData("sshr v0.2s, v1.2s, #0")]
    [InlineData("cmeq v0.4s, v1.4s, #1")]
    [InlineData("cmlt v0.4s, v1.4s, v2.4s")]
    [InlineData("cmgt w0, w1, w2")]
    public void RefusesAFormItCannotEncode(string text)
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
