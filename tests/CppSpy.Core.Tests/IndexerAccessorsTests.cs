using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class IndexerAccessorsTests
{
    [Fact]
    public void MatchesInstanceIndexerSetter() =>
        Assert.True(IndexerAccessors.IsSetter("set_Item", 2, 3));

    [Theory]
    [InlineData("get_Item", false, 2)]
    [InlineData("get_Chars", true, 2)]
    public void MatchesInstanceIndexerGetter(string name, bool isString, int argCount) =>
        Assert.True(IndexerAccessors.IsGetter(name, isString, argCount));

    [Theory]
    [InlineData("get_Chars", false, 2)]
    [InlineData("get_Item", false, 1)]
    [InlineData("get_Name", true, 2)]
    public void RejectsOtherGetterCalls(string name, bool isString, int argCount) =>
        Assert.False(IndexerAccessors.IsGetter(name, isString, argCount));

    [Theory]
    [InlineData("get_Item", 2, 3)]
    [InlineData("set_Item", 1, 2)]
    [InlineData("set_Item", 2, 2)]
    [InlineData("set_Value", 2, 3)]
    public void RejectsOtherAccessorCalls(string name, int paramCount, int argCount) =>
        Assert.False(IndexerAccessors.IsSetter(name, paramCount, argCount));
}
