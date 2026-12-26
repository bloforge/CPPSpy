using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ConstantsCharLiteralTests
{
    [Theory]
    [InlineData('a', "'a'")]
    [InlineData('"', "'\"'")]
    [InlineData('\'', "'\\''")]
    [InlineData('\\', "'\\\\'")]
    [InlineData('\n', "'\\n'")]
    public void CharLiteralsAreValidCSharp(char value, string expected)
    {
        Assert.Equal(expected, Constants.CharLiteral(value));
    }
}
