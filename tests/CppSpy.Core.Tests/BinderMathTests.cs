using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderMathTests
{
    private static BoundScript Bind(string body) =>
        Binder.Bind(SyntaxTree.Parse("using System; using UnityEngine; public class C { " + body + " }"), new BindingFixture().Symbols(), new BindOptions());

    private static BoundExpression ReturnValue(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements)).Value!;

    [Theory]
    [InlineData("public float F(float a) { return Mathf.Abs(a); }", MathOp.Abs, CsTypeKind.Float)]
    [InlineData("public float F(float a) { return MathF.Sqrt(a); }", MathOp.Sqrt, CsTypeKind.Float)]
    [InlineData("public double F(double a) { return Math.Floor(a); }", MathOp.Floor, CsTypeKind.Double)]
    [InlineData("public float F(float a) { return Mathf.Ceil(a); }", MathOp.Ceiling, CsTypeKind.Float)]
    [InlineData("public double F(double a) { return System.Math.Ceiling(a); }", MathOp.Ceiling, CsTypeKind.Double)]
    [InlineData("public int F(float a) { return Mathf.RoundToInt(a); }", MathOp.RoundToInt, CsTypeKind.Int)]
    [InlineData("public int F(int a, int b) { return Math.Max(a, b); }", MathOp.Max, CsTypeKind.Int)]
    [InlineData("public long F(long a) { return Math.Abs(a); }", MathOp.Abs, CsTypeKind.Long)]
    public void Math_calls_bind_to_instructions(string body, MathOp op, CsTypeKind kind)
    {
        var script = Bind(body);
        Assert.Empty(script.Diagnostics);
        var math = Assert.IsType<BoundMath>(ReturnValue(script));
        Assert.Equal(op, math.Op);
        Assert.Equal(kind, math.Type.Kind);
    }

    [Fact]
    public void Mixed_min_arguments_are_promoted()
    {
        var script = Bind("public float F(int a, float b) { return Math.Min(a, b); }");
        Assert.Empty(script.Diagnostics);
        var math = Assert.IsType<BoundMath>(ReturnValue(script));
        Assert.All(math.Arguments, argument => Assert.Equal(CsTypeKind.Float, argument.Type.Kind));
    }

    [Fact]
    public void Int_argument_to_math_sqrt_becomes_double()
    {
        var script = Bind("public double F(int a) { return Math.Sqrt(a); }");
        Assert.Empty(script.Diagnostics);
        Assert.Equal(CsTypeKind.Double, Assert.IsType<BoundMath>(ReturnValue(script)).Arguments[0].Type.Kind);
    }

    [Fact]
    public void Round_with_digits_is_not_an_instruction()
    {
        var script = Bind("public double F(double a) { return Math.Round(a, 2); }");
        Assert.DoesNotContain(script.Methods.SelectMany(method => method.Body.Statements), statement => statement is BoundReturn { Value: BoundMath });
    }

    [Fact]
    public void Double_argument_to_mathf_is_not_narrowed()
    {
        var script = Bind("public float F(double a) { return Mathf.Sqrt(a); }");
        Assert.DoesNotContain(script.Methods.SelectMany(method => method.Body.Statements), statement => statement is BoundReturn { Value: BoundMath });
    }

    [Theory]
    [InlineData("Math", true)]
    [InlineData("Mathf", false)]
    public void Only_math_abs_on_ints_checks_overflow(string owner, bool expected)
    {
        var script = Bind($"public int F(int a) {{ return {owner}.Abs(a); }}");
        Assert.Equal(expected, Assert.IsType<BoundMath>(ReturnValue(script)).Checked);
    }

    [Fact]
    public void Mathf_clamp_binds_three_operands()
    {
        var script = Bind("public int F(int v, int lo, int hi) { return Mathf.Clamp(v, lo, hi); }");
        Assert.Empty(script.Diagnostics);
        var math = Assert.IsType<BoundMath>(ReturnValue(script));
        Assert.Equal(MathOp.Clamp, math.Op);
        Assert.Equal(3, math.Arguments.Count);
        Assert.Equal(CsTypeKind.Int, math.Type.Kind);
    }

    [Fact]
    public void Mathf_clamp01_clamps_between_zero_and_one()
    {
        var script = Bind("public float F(float v) { return Mathf.Clamp01(v); }");
        Assert.Empty(script.Diagnostics);
        var math = Assert.IsType<BoundMath>(ReturnValue(script));
        Assert.Equal(0f, Assert.IsType<BoundLiteral>(math.Arguments[1]).Value);
        Assert.Equal(1f, Assert.IsType<BoundLiteral>(math.Arguments[2]).Value);
    }

    [Fact]
    public void Mathf_clamp01_of_an_int_returns_a_float()
    {
        var script = Bind("public float F(int v) { return Mathf.Clamp01(v); }");
        Assert.Empty(script.Diagnostics);
        Assert.Equal(CsTypeKind.Float, Assert.IsType<BoundMath>(ReturnValue(script)).Type.Kind);
    }

    [Fact]
    public void Mathf_lerp_clamps_its_fraction()
    {
        var script = Bind("public float F(float a, float b, float t) { return Mathf.Lerp(a, b, t); }");
        Assert.Empty(script.Diagnostics);
        var math = Assert.IsType<BoundMath>(ReturnValue(script));
        Assert.Equal(MathOp.Lerp, math.Op);
        Assert.Equal(MathOp.Clamp, Assert.IsType<BoundMath>(math.Arguments[2]).Op);
    }

    [Fact]
    public void Mathf_lerp_unclamped_keeps_its_fraction()
    {
        var script = Bind("public float F(float a, float b, float t) { return Mathf.LerpUnclamped(a, b, t); }");
        Assert.Empty(script.Diagnostics);
        Assert.IsType<BoundVariableAccess>(Assert.IsType<BoundMath>(ReturnValue(script)).Arguments[2]);
    }

    [Theory]
    [InlineData("Mathf.Min", MathOp.SelectMin)]
    [InlineData("Mathf.Max", MathOp.SelectMax)]
    [InlineData("MathF.Min", MathOp.Min)]
    [InlineData("Math.Max", MathOp.Max)]
    public void Mathf_min_and_max_keep_unity_semantics(string call, MathOp expected)
    {
        var script = Bind($"public float F(float a, float b) {{ return {call}(a, b); }}");
        Assert.Empty(script.Diagnostics);
        Assert.Equal(expected, Assert.IsType<BoundMath>(ReturnValue(script)).Op);
    }
}
