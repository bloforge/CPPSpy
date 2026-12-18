using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ImplicitBaseCallTests
{
    [Fact]
    public void BaseConstructorWithOnlyThisIsImplicit() =>
        Assert.True(ImplicitBaseCall.Matches(".ctor", 4, 9, true, 1));

    [Theory]
    [InlineData(".ctor", 9, 9, true, 1)]
    [InlineData(".ctor", 4, 9, true, 2)]
    [InlineData(".ctor", 4, 9, false, 1)]
    [InlineData("Start", 4, 9, true, 1)]
    public void OtherCallsAreKept(string name, int calleeType, int ownerType, bool ownerIsCtor, int argCount) =>
        Assert.False(ImplicitBaseCall.Matches(name, calleeType, ownerType, ownerIsCtor, argCount));
}
