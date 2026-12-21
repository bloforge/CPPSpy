using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterMathTests
{
    [Theory]
    [InlineData(FOp.Abs, true, "Math.Abs")]
    [InlineData(FOp.Abs, false, "MathF.Abs")]
    [InlineData(FOp.Sqrt, true, "Math.Sqrt")]
    [InlineData(FOp.Sqrt, false, "MathF.Sqrt")]
    [InlineData(FOp.Floor, true, "Math.Floor")]
    [InlineData(FOp.Floor, false, "MathF.Floor")]
    [InlineData(FOp.Ceil, true, "Math.Ceiling")]
    [InlineData(FOp.Ceil, false, "MathF.Ceiling")]
    [InlineData(FOp.Trunc, true, "Math.Truncate")]
    [InlineData(FOp.Trunc, false, "MathF.Truncate")]
    [InlineData(FOp.Round, true, "Math.Round")]
    [InlineData(FOp.Round, false, "MathF.Round")]
    [InlineData(FOp.Max, true, "Math.Max")]
    [InlineData(FOp.Max, false, "MathF.Max")]
    [InlineData(FOp.Min, true, "Math.Min")]
    [InlineData(FOp.Min, false, "MathF.Min")]
    public void SingleUnaryMathCallMatchesTheInstructionWidth(FOp op, bool isDouble, string expected)
    {
        Assert.Equal(expected, BodyEmitter.MathCall(op, isDouble));
    }

    [Theory]
    [InlineData(FOp.Max, true, "System.Math.Max")]
    [InlineData(FOp.Sqrt, false, "System.MathF.Sqrt")]
    public void CompileSafeOutputNamesSystemMath(FOp op, bool isDouble, string expected)
    {
        Assert.Equal(expected, BodyEmitter.MathCall(op, isDouble, compileSafe: true));
    }
}
