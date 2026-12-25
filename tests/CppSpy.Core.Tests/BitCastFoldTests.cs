using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BitCastFoldTests
{
    private static readonly Expr FloatValue = new Load(new Const(0x1000), 4, IsFloat: true);

    [Fact]
    public void FloatToBitsAndBackIsRemoved()
    {
        Expr roundTrip = new Cvt(CvtKind.BitsToFloat, new Cvt(CvtKind.FloatToBits, FloatValue, 32, 32), 32, 32);
        Assert.Equal(FloatValue, Simplify.Fold(roundTrip));
    }

    [Fact]
    public void MismatchedWidthsAreKept()
    {
        Expr mixed = new Cvt(CvtKind.BitsToFloat, new Cvt(CvtKind.FloatToBits, FloatValue, 32, 32), 64, 64);
        Assert.Equal(mixed, Simplify.Fold(mixed));
    }
}
