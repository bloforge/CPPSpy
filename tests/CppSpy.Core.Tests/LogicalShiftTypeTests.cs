using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class LogicalShiftTypeTests
{
    private static LoweringContext ContextWith(Var variable, CsType type)
    {
        var context = new LoweringContext { Env = null!, Fn = null!, Method = null!, Sig = null! };
        context.Types[variable] = type;
        return context;
    }

    [Fact]
    public void ALogicalShiftOfASignedValueIsUnsigned()
    {
        var value = new Var(RegClass.Int, 0);
        var shift = new Bin(BinOp.LShr, new VarRef(value), new Const(23, 32), 32);
        Assert.Equal(CsType.UInt32, Il2CppLowering.TypeOf(ContextWith(value, CsType.Int32), shift));
    }

    [Fact]
    public void AnArithmeticShiftStaysSigned()
    {
        var value = new Var(RegClass.Int, 0);
        var shift = new Bin(BinOp.AShr, new VarRef(value), new Const(23, 32), 32);
        Assert.Equal(CsType.Int32, Il2CppLowering.TypeOf(ContextWith(value, CsType.Int32), shift));
    }

    [Fact]
    public void ALogicalShiftOfAnUnsignedValueStaysUnsigned()
    {
        var value = new Var(RegClass.Int, 0);
        var shift = new Bin(BinOp.LShr, new VarRef(value), new Const(3, 64), 64);
        Assert.Equal(CsType.UInt64, Il2CppLowering.TypeOf(ContextWith(value, CsType.UInt64), shift));
    }
}
