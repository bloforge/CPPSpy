using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ConstantsEnumCastTests
{
    [Fact]
    public void NegativeValueIsWrappedInParentheses()
    {
        Assert.Equal("(State)(-1)", Constants.EnumCast("State", "-1"));
    }

    [Fact]
    public void PositiveValueIsNotWrapped()
    {
        Assert.Equal("(State)7", Constants.EnumCast("State", "7"));
    }
}
