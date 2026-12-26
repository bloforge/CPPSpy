using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ConstantsDoubleLiteralTests
{
    [Theory]
    [InlineData(2.0, "2.0")]
    [InlineData(2.5, "2.5")]
    [InlineData(1e300, "1E+300")]
    public void WholeDoublesKeepADecimalPoint(double value, string expected)
    {
        Assert.Equal(expected, Constants.DoubleLiteral(value));
    }
}
