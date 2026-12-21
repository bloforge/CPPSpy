using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderRefOutTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundCall FirstCall(BoundScript script, string methodName)
    {
        var method = script.Methods.Single(m => m.Name == methodName);
        var statement = Assert.IsType<BoundExpressionStatement>(method.Body.Statements[^1]);
        return Assert.IsType<BoundCall>(statement.Expression);
    }

    [Fact]
    public void Ref_and_out_parameters_are_marked_by_ref()
    {
        var script = Bind("public class C { public void F(ref int x, out int y) { y = x; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var method = Assert.Single(script.Methods);
        Assert.True(method.Parameters[0].ByRef);
        Assert.True(method.Parameters[1].ByRef);
        Assert.Equal(CsTypeKind.Int, method.Parameters[0].Type.Kind);
    }

    [Fact]
    public void Ref_argument_binds_to_the_variable_place()
    {
        var script = Bind("public class C { public void F() { int x = 0; G(ref x); } public void G(ref int y) { } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var call = FirstCall(script, "F");
        Assert.Equal("G", call.Method.Name);
        Assert.True(call.Method.ParameterByRef[0]);
        Assert.IsType<BoundVariableAccess>(call.Arguments[0]);
    }

    [Fact]
    public void Out_argument_to_a_field_binds_to_the_field_place()
    {
        var script = Bind("public class C { public int f; public void F() { G(out f); } public void G(out int y) { y = 1; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        Assert.IsType<BoundFieldAccess>(FirstCall(script, "F").Arguments[0]);
    }

    [Fact]
    public void Ref_argument_to_a_value_parameter_is_rejected()
    {
        var script = Bind("public class C { public void F() { int x = 0; G(ref x); } public void G(int y) { } }", new BindingFixture());

        Assert.NotEmpty(script.Diagnostics);
    }

    [Fact]
    public void Value_argument_to_a_ref_parameter_is_rejected()
    {
        var script = Bind("public class C { public void F() { int x = 0; G(x); } public void G(ref int y) { } }", new BindingFixture());

        Assert.NotEmpty(script.Diagnostics);
    }

    [Fact]
    public void New_method_calls_carry_the_script_method_index()
    {
        var script = Bind("public class C { public void F() { G(); } public void G() { } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        Assert.Equal(1, FirstCall(script, "F").Method.ScriptMethod);
    }
}
