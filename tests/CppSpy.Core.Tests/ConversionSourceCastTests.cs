using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ConversionSourceCastTests
{
    private static readonly Expr Value = new Load(new Const(0x1000), 4);

    [Fact]
    public void UnsignedConversionOfSignedIntCastsToUint()
    {
        Assert.Equal("(uint)", BodyEmitter.SourceCast(new Cvt(CvtKind.UIntToFloat, Value, 32, 32), CsType.Int32));
    }

    [Fact]
    public void UnsignedConversionOfLongCastsToUlong()
    {
        Assert.Equal("(ulong)", BodyEmitter.SourceCast(new Cvt(CvtKind.UIntToFloat, Value, 64, 64), CsType.Int64));
    }

    [Fact]
    public void SignedConversionOfUintCastsToInt()
    {
        Assert.Equal("(int)", BodyEmitter.SourceCast(new Cvt(CvtKind.SIntToFloat, Value, 32, 32), CsType.UInt32));
    }

    [Fact]
    public void MatchingSignsNeedNoCast()
    {
        Assert.Null(BodyEmitter.SourceCast(new Cvt(CvtKind.SIntToFloat, Value, 32, 32), CsType.Int32));
        Assert.Null(BodyEmitter.SourceCast(new Cvt(CvtKind.UIntToFloat, Value, 32, 32), CsType.UInt32));
    }

    [Fact]
    public void NarrowUnsignedSourceNeedsNoCast()
    {
        Assert.Null(BodyEmitter.SourceCast(new Cvt(CvtKind.SIntToFloat, Value, 32, 32), CsType.UInt8));
    }
}
