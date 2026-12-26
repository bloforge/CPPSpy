using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterConstTests
{
    [Theory]
    [InlineData(42L, 32, "42")]
    [InlineData(0xFFFFFFFFL, 32, "-1")]
    [InlineData(0x12345L, 32, "0x12345")]
    [InlineData(-100000L, 64, "-100000")]
    [InlineData(-0x100000000L, 64, "-0x100000000")]
    [InlineData(0x100000000L, 64, "0x100000000L")]
    public void ConstantsAreWrittenAsValidLiterals(long value, int width, string expected)
    {
        Assert.Equal(expected, BodyEmitter.ConstText(new Const(value, width)));
    }
}
