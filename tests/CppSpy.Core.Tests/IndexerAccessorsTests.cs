using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class IndexerAccessorsTests
{
    [Fact]
    public void MatchesInstanceIndexerSetter() =>
        Assert.True(IndexerAccessors.IsSetter("set_Item", 2, 3));

    [Theory]
    [InlineData("get_Item", 2, 3)]
    [InlineData("set_Item", 1, 2)]
    [InlineData("set_Item", 2, 2)]
    [InlineData("set_Value", 2, 3)]
    public void RejectsOtherAccessorCalls(string name, int paramCount, int argCount) =>
        Assert.False(IndexerAccessors.IsSetter(name, paramCount, argCount));
}
