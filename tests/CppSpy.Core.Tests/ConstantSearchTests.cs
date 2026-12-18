using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class ConstantSearchTests
{
    private static uint Mov(int opc, bool wide, int hw, uint imm, int rd) =>
        (wide ? 0x80000000u : 0u) | ((uint)opc << 29) | 0x12800000u | ((uint)hw << 21) | (imm << 5) | (uint)rd;

    private static uint Movn(bool wide, int hw, uint imm, int rd) => Mov(0, wide, hw, imm, rd);
    private static uint Movz(bool wide, int hw, uint imm, int rd) => Mov(2, wide, hw, imm, rd);
    private static uint Movk(bool wide, int hw, uint imm, int rd) => Mov(3, wide, hw, imm, rd);

    private static ConstantQuery Q(string text) => ConstantQuery.Parse(text)!;

    [Fact]
    public void FloatLoadedThroughWRegisterPairMatches()
    {
        uint bits = BitConverter.SingleToUInt32Bits(1611f);
        Assert.True(ConstantMatcher.MatchesPair(Movz(false, 1, bits >> 16, 8), Movk(false, 0, bits & 0xFFFF, 8), Q("1611f")));
        Assert.False(ConstantMatcher.MatchesPair(Movz(true, 1, bits >> 16, 8), Movk(true, 0, bits & 0xFFFF, 8), Q("1611f")));
    }

    [Fact]
    public void FloatLoadedThroughOneMovzMatches() => Assert.True(ConstantMatcher.MatchesSingle(Movz(false, 1, 0x3F80, 8), Q("1f")));

    [Fact]
    public void MovzDecodesShiftedImmediate()
    {
        Assert.True(A64Move.TryMovWide(Movz(true, 1, 0x1611, 0), 0, out ulong value));
        Assert.Equal(0x16110000UL, value);
    }

    [Fact]
    public void MovnInvertsItsImmediate()
    {
        Assert.True(A64Move.TryMovWide(Movn(false, 0, 0, 0), 0, out ulong value));
        Assert.Equal(0xFFFFFFFFUL, value);
    }

    [Fact]
    public void MovkKeepsOtherHalfwords()
    {
        Assert.True(A64Move.TryMovWide(Movk(true, 1, 0xABCD, 0), 0x12345678UL, out ulong value));
        Assert.Equal(0xABCD5678UL, value);
    }

    [Fact]
    public void Movw32RejectsShiftAboveSixteen()
    {
        Assert.False(A64Move.TryMovWide(Movz(false, 2, 1, 0), 0, out _));
    }

    [Fact]
    public void FmovDecodesSingleOne()
    {
        Assert.True(A64Move.TryFmovImmediate(0x1E2E1000, out ulong bits, out bool isDouble));
        Assert.False(isDouble);
        Assert.Equal(0x3F800000UL, bits);
    }

    [Fact]
    public void FmovDecodesDoubleOne()
    {
        Assert.True(A64Move.TryFmovImmediate(0x1E6E1000, out ulong bits, out bool isDouble));
        Assert.True(isDouble);
        Assert.Equal(0x3FF0000000000000UL, bits);
    }

    [Fact]
    public void FmovIgnoresOtherInstructions()
    {
        Assert.False(A64Move.TryFmovImmediate(0xD503201F, out _, out _));
    }

    [Fact]
    public void ParsesHexDecimalNegativeAndFloat()
    {
        var hex = Q("0x1611");
        Assert.Equal(ConstantKind.Integer, hex.Kind);
        Assert.Equal(0x1611UL, hex.Bits);
        Assert.True(hex.Narrow);

        Assert.Equal(5649UL, Q("5649").Bits);
        Assert.Equal(ulong.MaxValue, Q("-1").Bits);
        Assert.Equal(ConstantKind.Single, Q("1611f").Kind);
        Assert.Equal(BitConverter.SingleToUInt32Bits(1611f), (uint)Q("1611f").Bits);
        Assert.Equal(ConstantKind.Single, Q("1.5").Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"text\"")]
    [InlineData("PlayerHealth")]
    [InlineData("0xZZ")]
    public void RejectsNonConstants(string text)
    {
        Assert.Null(ConstantQuery.Parse(text));
    }

    [Fact]
    public void SingleMovzMatchesNarrowAndWideRegisters()
    {
        Assert.True(ConstantMatcher.MatchesSingle(Movz(false, 0, 0x1611, 0), Q("5649")));
        Assert.True(ConstantMatcher.MatchesSingle(Movz(true, 0, 0x1611, 3), Q("0x1611")));
        Assert.False(ConstantMatcher.MatchesSingle(Movz(true, 0, 0x1612, 3), Q("0x1611")));
    }

    [Fact]
    public void MovnMatchesNegativeOneInThirtyTwoBits()
    {
        Assert.True(ConstantMatcher.MatchesSingle(Movn(false, 0, 0, 0), Q("-1")));
        Assert.True(ConstantMatcher.MatchesSingle(Movn(false, 0, 0, 0), Q("0xFFFFFFFF")));
    }

    [Fact]
    public void MovkIsNotAMatchByItself()
    {
        Assert.False(ConstantMatcher.MatchesSingle(Movk(false, 0, 0x1611, 0), Q("0x1611")));
    }

    [Fact]
    public void MovzThenMovkMatchesTwoInstructionConstant()
    {
        uint first = Movz(false, 0, 0x1234, 0);
        uint second = Movk(false, 1, 0x5678, 0);
        Assert.True(ConstantMatcher.MatchesPair(first, second, Q("0x56781234")));
        Assert.False(ConstantMatcher.MatchesPair(first, second, Q("0x56781235")));
    }

    [Fact]
    public void MovkOnAnotherRegisterDoesNotPair()
    {
        Assert.False(ConstantMatcher.MatchesPair(Movz(false, 0, 0x1234, 0), Movk(false, 1, 0x5678, 1), Q("0x56781234")));
    }

    [Fact]
    public void FmovMatchesFloatQuery()
    {
        Assert.True(ConstantMatcher.MatchesSingle(0x1E2E1000, Q("1f")));
        Assert.False(ConstantMatcher.MatchesSingle(0x1E2E1000, Q("1")));
    }

    [Fact]
    public void SingleLiteralPoolMatchesFloatQuery()
    {
        uint word = 0x1C000000;
        byte[] pool = BitConverter.GetBytes(1611f);
        Assert.True(ConstantMatcher.MatchesLiteral(word, pool, Q("1611f")));
        Assert.False(ConstantMatcher.MatchesLiteral(word, BitConverter.GetBytes(1612f), Q("1611f")));
    }

    [Fact]
    public void IntegerLiteralPoolMatchesBothWidths()
    {
        Assert.True(ConstantMatcher.MatchesLiteral(0x18000000, BitConverter.GetBytes(5649), Q("5649")));
        Assert.True(ConstantMatcher.MatchesLiteral(0x58000000, BitConverter.GetBytes(5649L), Q("5649")));
        Assert.False(ConstantMatcher.MatchesLiteral(0x58000000, BitConverter.GetBytes(5649L), Q("1611f")));
    }

    [Fact]
    public void NonLiteralWordDoesNotReadPool()
    {
        Assert.False(ConstantMatcher.MatchesLiteral(0xD503201F, BitConverter.GetBytes(5649), Q("5649")));
    }
}
