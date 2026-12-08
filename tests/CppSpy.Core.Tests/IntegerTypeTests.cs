using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class IntegerTypeTests
{
    private static readonly LoweringContext Context = new() { Env = null!, Fn = null!, Method = null!, Sig = null! };

    private static VarRef Typed(CsType type) => new(new Var(RegClass.Int, 0) { Type = type });

    [Fact]
    public void WideningKeepsTheTypeOfTheValue()
    {
        Assert.Equal(CsType.Int32, Il2CppLowering.TypeOf(Context, new Ext(false, 32, Typed(CsType.Int32))));
        Assert.Equal(CsType.Int32, Il2CppLowering.TypeOf(Context, new Ext(false, 32, Typed(CsType.Unknown))));
    }

    [Fact]
    public void NarrowingKeepsTheSignOfAWiderValue()
    {
        Assert.Equal(CsType.UInt32, Il2CppLowering.TypeOf(Context, new Trunc(Typed(CsType.UInt64), 32)));
        Assert.Equal(CsType.Int32, Il2CppLowering.TypeOf(Context, new Trunc(Typed(CsType.Int64), 32)));
    }

    [Fact]
    public void ASmallUnsignedValueReadAs32BitsIsAnInt()
    {
        Assert.Equal(CsType.Int32, Il2CppLowering.TypeOf(Context, new Trunc(Typed(CsType.UInt16), 32)));
    }
}
