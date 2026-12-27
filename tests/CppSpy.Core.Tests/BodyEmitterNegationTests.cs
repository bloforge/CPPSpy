using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterNegationTests
{
    [Fact]
    public void NegativeConstantStartsWithMinus()
    {
        Assert.True(BodyEmitter.StartsWithMinus(new Const(-5, 64)));
        Assert.True(BodyEmitter.StartsWithMinus(new FConst(-1.5, false)));
    }

    [Fact]
    public void NestedNegationStartsWithMinus()
    {
        Assert.True(BodyEmitter.StartsWithMinus(new Un(UnOp.Neg, new Const(3, 32))));
    }

    [Fact]
    public void PositiveConstantDoesNotStartWithMinus()
    {
        Assert.False(BodyEmitter.StartsWithMinus(new Const(5, 32)));
        Assert.False(BodyEmitter.StartsWithMinus(new FConst(double.NegativeInfinity, true)));
    }
}
