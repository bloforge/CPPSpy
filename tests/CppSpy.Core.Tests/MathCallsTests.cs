using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class MathCallsTests
{
    [Theory]
    [InlineData("sinf", "Sin", 1, false)]
    [InlineData("sin", "Sin", 1, true)]
    [InlineData("atan2f", "Atan2", 2, false)]
    [InlineData("pow", "Pow", 2, true)]
    [InlineData("ceilf", "Ceiling", 1, false)]
    [InlineData("fmod", "%", 2, true)]
    public void LibmNamesMapToMathMethods(string name, string method, int arity, bool isDouble)
    {
        Assert.Equal((method, arity, isDouble), MathCalls.Lookup(name));
    }

    [Theory]
    [InlineData("memcpy")]
    [InlineData("f")]
    [InlineData("roundf")]
    [InlineData("sincosf")]
    public void OtherNamesAreNotMath(string name)
    {
        Assert.Null(MathCalls.Lookup(name));
    }

    [Fact]
    public void CompileSafeNamesSystem()
    {
        Assert.Equal("System.MathF.Acos", MathCalls.CSharpName("Acos", false, true));
        Assert.Equal("Math.Acos", MathCalls.CSharpName("Acos", true, false));
    }

    [Fact]
    public void FloatCallBecomesAMathIntrinsicOnTheFirstVectorRegister()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        var block = ForEachFixture.Block(function, 0x1000);
        var input = new Var(RegClass.Float, 0, 1) { Bits = 32 };
        var output = new Var(RegClass.Float, 0, 2);
        var call = new CallStmt(new DirectTarget(0x2000)) { Outputs = { output } };
        for (int i = 0; i < 16; i++) call.RegArgs.Add(i == 8 ? new VarRef(input) : new Undef());
        ForEachFixture.Add(block, call);
        Assert.True(Il2CppLowering.LowerMathCall(context, block, call, "acosf"));
        var assign = Assert.IsType<Assign>(Assert.Single(block.Stmts));
        Assert.Same(output, assign.Dst);
        var intrinsic = Assert.IsType<Intrinsic>(assign.Value);
        Assert.Equal("acosf", intrinsic.Name);
        Assert.Equal(32, intrinsic.Width);
        Assert.Single(intrinsic.Args);
    }

    [Fact]
    public void CallWithoutTheVectorArgumentIsLeftAlone()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        var block = ForEachFixture.Block(function, 0x1000);
        var call = new CallStmt(new DirectTarget(0x2000));
        for (int i = 0; i < 16; i++) call.RegArgs.Add(new Undef());
        ForEachFixture.Add(block, call);
        Assert.False(Il2CppLowering.LowerMathCall(context, block, call, "powf"));
        Assert.Same(call, Assert.Single(block.Stmts));
    }
}
