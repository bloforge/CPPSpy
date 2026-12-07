using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class StructReturnTests
{
    [Fact]
    public void FloatFieldsFormAHomogeneousFloatAggregate()
    {
        var components = HookBuilder.HfaComponents(new (byte, bool)[] { (Et.R4, false), (Et.R4, false), (Et.R4, false) });
        Assert.Equal(new byte[] { Et.R4, Et.R4, Et.R4 }, components);
    }

    [Fact]
    public void StaticFieldsAreNotPartOfTheAggregate()
    {
        var components = HookBuilder.HfaComponents(new (byte, bool)[] { (Et.R4, false), (Et.R4, true), (Et.R4, false) });
        Assert.Equal(new byte[] { Et.R4, Et.R4 }, components);
    }

    [Theory]
    [InlineData(Et.R4, Et.R8)]
    [InlineData(Et.I4, Et.I4)]
    [InlineData(Et.R4, Et.I4)]
    public void MixedOrIntegerFieldsAreNotAggregates(byte first, byte second) =>
        Assert.Null(HookBuilder.HfaComponents(new (byte, bool)[] { (first, false), (second, false) }));

    [Fact]
    public void MoreThanFourFloatsAreNotAggregates() =>
        Assert.Null(HookBuilder.HfaComponents(Enumerable.Repeat((Et.R4, false), 5).ToArray()));

    [Fact]
    public void StructWithoutInstanceFieldsIsNotAnAggregate() =>
        Assert.Null(HookBuilder.HfaComponents(new (byte, bool)[] { (Et.R4, true) }));

    [Fact]
    public void FloatComponentsLoadWithMovzAndFmovIntoEachRegister()
    {
        var words = HookBuilder.StructWords(new[] { Et.R4, Et.R4, Et.R4 }, "1, 0, 0", "Vector3");
        Assert.True(words.IsOk, words.Error);
        Assert.Equal(new uint[]
        {
            0x52800009u, 0x72A7F009u, 0x1E270120u,
            0x52800009u, 0x1E270121u,
            0x52800009u, 0x1E270122u,
        }, words.Value!);
    }

    [Fact]
    public void DoubleComponentsLoadWithMovzMovkAndFmovIntoEachRegister()
    {
        var words = HookBuilder.StructWords(new[] { Et.R8, Et.R8 }, "1.0, 0", "Vector2d");
        Assert.True(words.IsOk, words.Error);
        Assert.Equal(new uint[] { 0xD2800009u, 0xF2E7FE09u, 0x9E670120u, 0xD2800009u, 0x9E670121u }, words.Value!);
    }

    [Theory]
    [InlineData("1, 2")]
    [InlineData("")]
    [InlineData("1, 2, 3, 4")]
    public void WrongNumberOfComponentsIsRefused(string value)
    {
        var words = HookBuilder.StructWords(new[] { Et.R4, Et.R4, Et.R4 }, value, "Vector3");
        Assert.False(words.IsOk);
        Assert.Contains("Vector3 needs 3 numbers", words.Error);
    }

    [Fact]
    public void NonNumericComponentIsRefused()
    {
        var words = HookBuilder.StructWords(new[] { Et.R4, Et.R4 }, "1, abc", "Vector2");
        Assert.False(words.IsOk);
        Assert.Equal("expected a number, got abc", words.Error);
    }

    [Theory]
    [InlineData(0x52800009u, "movz w9, #0")]
    [InlineData(0x72A7F009u, "movk w9, #0x3f80, lsl #16")]
    [InlineData(0x1E270120u, "fmov s0, w9")]
    [InlineData(0x1E270122u, "fmov s2, w9")]
    [InlineData(0xF2E7FE09u, "movk x9, #0x3ff0, lsl #48")]
    [InlineData(0x9E670121u, "fmov d1, x9")]
    public void CapstoneDecodesTheStructReturnWords(uint word, string expected)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var decoded = Arm64Disassembler.Disassemble(bytes, 0);
        Assert.Single(decoded);
        Assert.Equal(expected, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
    }
}
