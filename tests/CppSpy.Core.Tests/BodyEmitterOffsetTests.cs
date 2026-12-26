using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterOffsetTests
{
    [Fact]
    public void NegativeIntConstantIsNegated()
    {
        Assert.Equal(5, BodyEmitter.NegatedOffset(new Const(0xFFFFFFFB, 32)));
    }

    [Fact]
    public void NegativeLongConstantIsNegated()
    {
        Assert.Equal(16, BodyEmitter.NegatedOffset(new Const(-16, 64)));
    }

    [Fact]
    public void PositiveConstantIsKept()
    {
        Assert.Null(BodyEmitter.NegatedOffset(new Const(8, 32)));
    }

    [Fact]
    public void MinimumValuesAreKept()
    {
        Assert.Null(BodyEmitter.NegatedOffset(new Const(int.MinValue, 32)));
        Assert.Null(BodyEmitter.NegatedOffset(new Const(long.MinValue, 64)));
    }

    [Fact]
    public void NarrowConstantsAreKept()
    {
        Assert.Null(BodyEmitter.NegatedOffset(new Const(0xFF, 8)));
    }
}
