using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterFloatTests
{
    [Theory]
    [InlineData(1.0, "1.0")]
    [InlineData(-0.0, "-0.0")]
    [InlineData(0.5, "0.5")]
    [InlineData(1e20, "1E+20")]
    [InlineData(-3.0, "-3.0")]
    public void DoubleConstantsAreNotWrittenAsIntegers(double value, string expected)
    {
        Assert.Equal(expected, BodyEmitter.FormatFloat(new FConst(value, true)));
    }

    [Theory]
    [InlineData(1.0, "1f")]
    [InlineData(0.25, "0.25f")]
    public void FloatConstantsKeepTheSuffix(double value, string expected)
    {
        Assert.Equal(expected, BodyEmitter.FormatFloat(new FConst(value, false)));
    }
}
