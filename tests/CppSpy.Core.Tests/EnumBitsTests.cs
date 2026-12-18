using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class EnumBitsTests
{
    [Theory]
    [InlineData(ulong.MaxValue, -1L)]
    [InlineData(0x8000000000000000UL, long.MinValue)]
    [InlineData(5UL, 5L)]
    [InlineData(-3L, -3L)]
    [InlineData(-1, -1L)]
    [InlineData(0xFFFFFFFFu, 0xFFFFFFFFL)]
    [InlineData((byte)200, 200L)]
    [InlineData((sbyte)-128, -128L)]
    public void KeepsTheBitsOfEveryUnderlyingType(object value, long expected) =>
        Assert.Equal(expected, Constants.EnumBits(value));
}
