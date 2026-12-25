using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class FloatBitsConstantTests
{
    [Fact]
    public void SingleBitPatternBecomesFloat()
    {
        Assert.Equal(new FConst(1f, false), BodyEmitter.BitsAsFloat(0x3F800000, false));
    }

    [Fact]
    public void DoubleBitPatternBecomesDouble()
    {
        Assert.Equal(new FConst(0.5, true), BodyEmitter.BitsAsFloat(0x3FE0000000000000, true));
    }

    [Fact]
    public void SmallIntegersAreLeftAlone()
    {
        Assert.Null(BodyEmitter.BitsAsFloat(0, false));
        Assert.Null(BodyEmitter.BitsAsFloat(100, true));
    }
}
