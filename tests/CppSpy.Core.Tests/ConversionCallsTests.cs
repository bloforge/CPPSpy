using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ConversionCallsTests
{
    [Theory]
    [InlineData("op_Implicit")]
    [InlineData("op_Explicit")]
    public void MatchesStaticOneArgumentConversion(string name) =>
        Assert.True(ConversionCalls.IsStaticConversion(name, true, 1));

    [Theory]
    [InlineData("op_Addition", true, 1)]
    [InlineData("op_Implicit", false, 1)]
    [InlineData("op_Implicit", true, 2)]
    [InlineData("op_Explicit", true, 0)]
    public void RejectsOtherCalls(string name, bool isStatic, int argCount) =>
        Assert.False(ConversionCalls.IsStaticConversion(name, isStatic, argCount));
}
