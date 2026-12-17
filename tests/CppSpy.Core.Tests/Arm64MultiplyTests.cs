using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64MultiplyTests
{
    private const ulong Pc = 0x1000;

    public static TheoryData<string, uint> Encodings => new()
    {
        { "mneg x0, x1, x2", 0x9B02FC20u },
        { "mneg w0, w1, w2", 0x1B02FC20u },
        { "smull x0, w1, w2", 0x9B227C20u },
        { "umull x0, w1, w2", 0x9BA27C20u },
        { "smulh x0, x1, x2", 0x9B427C20u },
        { "umulh x0, x1, x2", 0x9BC27C20u },
        { "smaddl x12, w10, w11, x8", 0x9B2B214Cu },
        { "umaddl x0, w1, w2, x3", 0x9BA20C20u },
        { "smsubl x0, w1, w2, x3", 0x9B228C20u },
        { "umsubl x0, w1, w2, x3", 0x9BA28C20u },
    };

    public static TheoryData<uint, string> Readbacks => new()
    {
        { 0x9B02FC20u, "mneg x0, x1, x2" },
        { 0x1B02FC20u, "mneg w0, w1, w2" },
        { 0x9B227C20u, "smull x0, w1, w2" },
        { 0x9BA27C20u, "umull x0, w1, w2" },
        { 0x9B427C20u, "smulh x0, x1, x2" },
        { 0x9BC27C20u, "umulh x0, x1, x2" },
        { 0x9B2B214Cu, "smaddl x12, w10, w11, x8" },
        { 0x9BA28C20u, "umsubl x0, w1, w2, x3" },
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
    [InlineData("smull w0, w1, w2")]
    [InlineData("smull x0, x1, w2")]
    [InlineData("smull x0, w1, w2, x3")]
    [InlineData("smaddl x0, w1, w2, w3")]
    [InlineData("smaddl x0, w1, w2")]
    [InlineData("smaddl x0, x1, w2, x3")]
    [InlineData("smulh w0, w1, w2")]
    [InlineData("smulh x0, x1, w2")]
    [InlineData("mneg sp, x1, x2")]
    [InlineData("mneg x0, x1, w2")]
    public void RefusesAMultiplyItCannotEncode(string text)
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
