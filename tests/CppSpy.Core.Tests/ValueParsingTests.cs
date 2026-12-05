using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ValueParsingTests
{
    [Theory]
    [InlineData("0x10", 16L)]
    [InlineData("-0x10", -16L)]
    [InlineData("42", 42L)]
    [InlineData("-7", -7L)]
    public void ParsesIntegers(string text, long expected) => Assert.Equal(expected, HookBuilder.ParseInteger(text, Et.I4));

    [Fact]
    public void ParsesCharLiteral() => Assert.Equal((long)'a', HookBuilder.ParseInteger("'a'", Et.Char));

    [Fact]
    public void ParsesLargeUnsigned() => Assert.Equal(unchecked((long)ulong.MaxValue), HookBuilder.ParseInteger("18446744073709551615", Et.U8));

    [Theory]
    [InlineData("yes", true)]
    [InlineData("1", true)]
    [InlineData("FALSE", false)]
    [InlineData("off", false)]
    public void ParsesBools(string text, bool expected) => Assert.Equal(expected, HookBuilder.ParseBool(text));

    [Fact]
    public void TrimsFloatSuffix() => Assert.Equal("1.5", HookBuilder.TrimSuffix("1.5f"));

    [Theory]
    [InlineData(Et.I1, 127L, true)]
    [InlineData(Et.I1, 128L, false)]
    [InlineData(Et.U2, -1L, false)]
    [InlineData(Et.U4, 4294967295L, true)]
    [InlineData(Et.I4, 2147483648L, false)]
    public void ChecksRange(byte code, long value, bool expected) => Assert.Equal(expected, HookBuilder.InRange(value, code));

    [Fact]
    public void MovesThirtyTwoBitConstant()
    {
        Assert.Equal(new[] { 0x528ACF00u, 0x72A24680u }, HookBuilder.Move(0, 0x12345678, wide: false).ToArray());
    }

    [Fact]
    public void SkipsZeroHalves()
    {
        Assert.Equal(new[] { 0xD2800020u }, HookBuilder.Move(0, 1, wide: true).ToArray());
    }

    [Fact]
    public void FindsFloatImmediate()
    {
        Assert.Equal(0x70u, HookBuilder.FloatImmediate(1.0, isDouble: false));
        Assert.Null(HookBuilder.FloatImmediate(0.1, isDouble: true));
    }
}
