using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderAssignmentTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundExpression LastExpression(BoundScript script)
    {
        var statements = Assert.Single(script.Methods).Body.Statements;
        return Assert.IsType<BoundExpressionStatement>(statements[^1]).Expression;
    }

    [Fact]
    public void Null_coalesce_assignment_stores_the_fallback_into_a_string_local()
    {
        var script = Bind("public class C { public void F() { string s = null; s ??= \"x\"; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var assignment = Assert.IsType<BoundAssignment>(LastExpression(script));
        var coalesce = Assert.IsType<BoundNullCoalesce>(assignment.Value);
        Assert.Equal(CsTypeKind.String, coalesce.Type.Kind);
    }

    [Fact]
    public void Null_coalesce_assignment_on_a_value_type_is_rejected()
    {
        var script = Bind("public class C { public void F() { int x = 0; x ??= 1; } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0019");
    }

    [Fact]
    public void Compound_add_on_byte_with_int_variable_narrows_the_result()
    {
        var script = Bind("public class C { public void F(int i) { byte b = 1; b += i; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var assignment = Assert.IsType<BoundAssignment>(LastExpression(script));
        var conversion = Assert.IsType<BoundConversion>(assignment.Value);
        Assert.Equal(ConversionKind.Numeric, conversion.Kind);
        Assert.Equal(CsTypeKind.Byte, conversion.Type.Kind);
    }

    [Fact]
    public void Compound_add_on_char_with_char_literal_is_accepted()
    {
        var script = Bind("public class C { public void F() { char c = 'a'; c += 'b'; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Compound_add_of_long_into_int_variable_is_accepted_like_csharp()
    {
        var script = Bind("public class C { public void F() { int x = 1; x += 5L; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var assignment = Assert.IsType<BoundAssignment>(LastExpression(script));
        Assert.Equal(CsTypeKind.Int, assignment.Value.Type.Kind);
    }

    [Fact]
    public void Compound_add_on_int_keeps_the_fast_path()
    {
        var script = Bind("public class C { public void F(int i) { int x = 1; x += i; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        Assert.IsType<BoundCompoundAssignment>(LastExpression(script));
    }
}
