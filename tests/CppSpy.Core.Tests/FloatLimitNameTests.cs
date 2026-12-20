using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FloatLimitNameTests
{
    [Theory]
    [InlineData(3.4028234663852886E+38, false, "float.MaxValue")]
    [InlineData(-3.4028234663852886E+38, false, "float.MinValue")]
    [InlineData(1.7976931348623157E+308, true, "double.MaxValue")]
    [InlineData(-1.7976931348623157E+308, true, "double.MinValue")]
    public void NamesTheLimitsOfEachFloatType(double value, bool isDouble, string expected) =>
        Assert.Equal(expected, Constants.FloatLimitName(value, isDouble));

    [Theory]
    [InlineData(3.4028234663852886E+38, true)]
    [InlineData(1.7976931348623157E+308, false)]
    [InlineData(1.09009005E+14, false)]
    [InlineData(1.5, true)]
    public void LeavesOtherValuesAsNumbers(double value, bool isDouble) =>
        Assert.Null(Constants.FloatLimitName(value, isDouble));
}
