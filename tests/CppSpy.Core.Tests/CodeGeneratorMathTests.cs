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

    [Fact]
    public void Float_clamp_compares_against_both_limits()
    {
        var v = Var(1, "v", CsTypes.Float, VariableKind.Parameter, 0);
        var lo = Var(2, "lo", CsTypes.Float, VariableKind.Parameter, 1);
        var hi = Var(3, "hi", CsTypes.Float, VariableKind.Parameter, 2);
        var text = Emitted(MathOp.Clamp, CsTypes.Float, CsTypes.Float, v, lo, hi);
        Assert.Contains("fcsel s0, s3, s1, gt", text);
        Assert.Contains("fcsel s0, s2, s0, mi", text);
    }

    [Fact]
    public void Int_clamp_selects_by_compare()
    {
        var v = Var(1, "v", CsTypes.Int, VariableKind.Parameter, 0);
        var lo = Var(2, "lo", CsTypes.Int, VariableKind.Parameter, 1);
        var hi = Var(3, "hi", CsTypes.Int, VariableKind.Parameter, 2);
        var text = Emitted(MathOp.Clamp, CsTypes.Int, CsTypes.Int, v, lo, hi);
        Assert.Contains("csel w0, w3, w1, gt", text);
        Assert.Contains("csel w0, w2, w0, lt", text);
    }

    [Fact]
    public void Float_lerp_adds_the_scaled_difference()
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Float, VariableKind.Parameter, 1);
        var t = Var(3, "t", CsTypes.Float, VariableKind.Parameter, 2);
        var text = Emitted(MathOp.Lerp, CsTypes.Float, CsTypes.Float, a, b, t);
        Assert.Contains("fsub s0, s2, s1", text);
        Assert.Contains("fmul s0, s0, s3", text);
        Assert.Contains("fadd s0, s1, s0", text);
    }

    [Theory]
    [InlineData(MathOp.SelectMin, "fcsel s0, s1, s0, mi")]
    [InlineData(MathOp.SelectMax, "fcsel s0, s1, s0, gt")]
    public void Unity_min_and_max_select_like_the_ternary(MathOp op, string expected)
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Float, VariableKind.Parameter, 1);
        var text = Emitted(op, CsTypes.Float, CsTypes.Float, a, b);
        Assert.Contains("fcmp s1, s0", text);
        Assert.Contains(expected, text);
        Assert.DoesNotContain("fmin", text);
        Assert.DoesNotContain("fmax", text);
    }
}
