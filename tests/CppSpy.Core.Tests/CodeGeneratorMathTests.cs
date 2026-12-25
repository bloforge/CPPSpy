using CppSpy.Core.Scripting.Binding;
using static CppSpy.Core.Tests.ScriptEmitFixtures;

namespace CppSpy.Core.Tests;

public class CodeGeneratorMathTests
{
    private static string Emitted(MathOp op, CsType type, CsType result, params BoundVariable[] parameters)
    {
        var arguments = parameters.Select(parameter => (BoundExpression)Read(parameter)).ToList();
        var method = Method("M", result, parameters, [], new BoundReturn(new BoundMath(op, arguments, result)));
        return string.Join("\n", Listing(Compile(method)));
    }

    [Theory]
    [InlineData(MathOp.Abs, "fabs s0, s0")]
    [InlineData(MathOp.Sqrt, "fsqrt s0, s0")]
    [InlineData(MathOp.Floor, "frintm s0, s0")]
    [InlineData(MathOp.Ceiling, "frintp s0, s0")]
    [InlineData(MathOp.Round, "frintn s0, s0")]
    [InlineData(MathOp.Truncate, "frintz s0, s0")]
    public void Float_math_is_one_instruction(MathOp op, string expected)
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        Assert.Contains(expected, Emitted(op, CsTypes.Float, CsTypes.Float, a));
    }

    [Fact]
    public void Double_sqrt_uses_d_registers()
    {
        var a = Var(1, "a", CsTypes.Double, VariableKind.Parameter, 0);
        Assert.Contains("fsqrt d0, d0", Emitted(MathOp.Sqrt, CsTypes.Double, CsTypes.Double, a));
    }

    [Theory]
    [InlineData(MathOp.RoundToInt, "fcvtns w0, s0")]
    [InlineData(MathOp.FloorToInt, "fcvtms w0, s0")]
    [InlineData(MathOp.CeilToInt, "fcvtps w0, s0")]
    public void Float_to_int_math_converts_in_one_step(MathOp op, string expected)
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        Assert.Contains(expected, Emitted(op, CsTypes.Float, CsTypes.Int, a));
    }

    [Theory]
    [InlineData(MathOp.Min, "fmin s0, s1, s0")]
    [InlineData(MathOp.Max, "fmax s0, s1, s0")]
    public void Float_min_and_max_keep_the_argument_order(MathOp op, string expected)
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Float, VariableKind.Parameter, 1);
        Assert.Contains(expected, Emitted(op, CsTypes.Float, CsTypes.Float, a, b));
    }

    [Theory]
    [InlineData(MathOp.Min, "csel w0, w1, w0, lt")]
    [InlineData(MathOp.Max, "csel w0, w1, w0, gt")]
    public void Int_min_and_max_select_by_compare(MathOp op, string expected)
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Int, VariableKind.Parameter, 1);
        var text = Emitted(op, CsTypes.Int, CsTypes.Int, a, b);
        Assert.Contains("cmp w1, w0", text);
        Assert.Contains(expected, text);
    }

    [Fact]
    public void Long_abs_negates_when_negative()
    {
        var a = Var(1, "a", CsTypes.Long, VariableKind.Parameter, 0);
        var text = Emitted(MathOp.Abs, CsTypes.Long, CsTypes.Long, a);
        Assert.Contains("cmp x0, #0", text);
        Assert.Contains("cneg x0, x0, lt", text);
    }

    [Fact]
    public void Checked_int_abs_throws_on_the_minimum_value()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("M", CsTypes.Int, [a], [], new BoundReturn(new BoundMath(MathOp.Abs, [Read(a)], CsTypes.Int, true)));
        var text = string.Join("\n", Listing(Compile(method)));
        Assert.Contains("b.lt", text);
    }

    [Fact]
    public void Unchecked_int_abs_has_no_overflow_branch()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        Assert.DoesNotContain("b.lt", Emitted(MathOp.Abs, CsTypes.Int, CsTypes.Int, a));
    }
}
