using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ConstantsEscapeTests
{
    [Theory]
    [InlineData("a\u2028b", "a\\u2028b")]
    [InlineData("a\u2029b", "a\\u2029b")]
    [InlineData("a\u0085b", "a\\u0085b")]
    [InlineData("a\u0001b", "a\\u0001b")]
    [InlineData("say \"hi\"", "say \\\"hi\\\"")]
    public void SpecialCharactersAreEscaped(string text, string expected)
    {
        Assert.Equal(expected, Constants.EscapeString(text));
    }
}
