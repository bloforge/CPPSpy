using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class StringConcatTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void StringParametersOfTwoToFourCountAreConcatenation(int count)
    {
        var parameters = Enumerable.Repeat("string", count).ToList();
        Assert.True(StringConcat.IsOperandList("Concat", parameters));
    }

    [Fact]
    public void FiveStringParametersUseTheArrayOverloadAndAreNotRewritten()
    {
        var parameters = Enumerable.Repeat("string", 5).ToList();
        Assert.False(StringConcat.IsOperandList("Concat", parameters));
    }

    [Fact]
    public void SingleStringParameterIsNotConcatenation()
    {
        Assert.False(StringConcat.IsOperandList("Concat", new List<string> { "string" }));
    }

    [Fact]
    public void ObjectParametersAreNotRewrittenToAddition()
    {
        Assert.False(StringConcat.IsOperandList("Concat", new List<string> { "object", "object" }));
    }

    [Fact]
    public void MixedParameterTypesAreNotConcatenation()
    {
        Assert.False(StringConcat.IsOperandList("Concat", new List<string> { "string", "int" }));
    }

    [Fact]
    public void OtherMethodNamesAreNotConcatenation()
    {
        Assert.False(StringConcat.IsOperandList("Join", new List<string> { "string", "string" }));
    }
}
