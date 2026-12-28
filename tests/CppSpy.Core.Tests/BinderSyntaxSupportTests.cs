using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderSyntaxSupportTests
{
    private static BoundScript Bind(string source) =>
        Binder.Bind(SyntaxTree.Parse(source), new BindingFixture().Symbols(), new BindOptions());

    private static BoundStatement[] Statements(BoundScript script, string methodName) =>
        Assert.Single(script.Methods, m => m.Name == methodName).Body.Statements.ToArray();

    [Fact]
    public void Out_var_declares_a_local_of_the_parameter_type()
    {
        var script = Bind("public class C { public void F() { G(out var y); int z = y; } public void G(out int v) { v = 1; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Contains(Assert.Single(script.Methods, m => m.Name == "F").Locals, v => v.Name == "y" && v.Type.Kind == CsTypeKind.Int);
    }

    [Fact]
    public void Out_with_explicit_type_declares_the_local()
    {
        var script = Bind("public class C { public void F() { G(out int y); int z = y; } public void G(out int v) { v = 1; } }");

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Out_with_a_type_that_does_not_match_is_rejected()
    {
        var script = Bind("public class C { public void F() { G(out string y); } public void G(out int v) { v = 1; } }");

        Assert.NotEmpty(script.Diagnostics);
    }

    [Fact]
    public void Out_discard_binds_without_a_name()
    {
        var script = Bind("public class C { public void F() { G(out _); } public void G(out int v) { v = 1; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Single(Statements(script, "F"));
    }

    [Fact]
    public void Discard_assignment_evaluates_the_value_and_binds_no_local()
    {
        var script = Bind("public class C { public int f; public void F() { _ = f == 1; } }");

        Assert.Empty(script.Diagnostics);
        var statement = Assert.IsType<BoundExpressionStatement>(Assert.Single(Statements(script, "F")));
        Assert.Equal(CsTypeKind.Bool, statement.Expression.Type.Kind);
    }

    [Fact]
    public void Pattern_variable_declares_a_local_of_the_tested_type()
    {
        var script = Bind("public class C { public bool F(object o) { if (o is string s) return s != null; return false; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Contains(Assert.Single(script.Methods, m => m.Name == "F").Locals, v => v.Name == "s" && v.Type.Kind == CsTypeKind.String);
    }

    [Fact]
    public void Pattern_variable_on_a_value_type_is_reported()
    {
        var script = Bind("public class C { public bool F(object o) { return o is int i; } }");

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0001");
    }

    [Fact]
    public void Unsupported_placeholder_is_reported_with_its_message()
    {
        var script = Bind("public class C { public void F() { global::CppSpy.Unsupported(\"CPPSpy could not reconstruct the call\"); } }");

        var diagnostic = Assert.Single(script.Diagnostics);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("SC0007", diagnostic.Code);
        Assert.Equal("CPPSpy could not reconstruct the call", diagnostic.Message);
    }

    [Fact]
    public void Typed_unsupported_placeholder_is_reported_with_its_message()
    {
        var script = Bind("public class C { public int F() { int value = global::CppSpy.Unsupported<int>(\"CPPSpy could not reconstruct the load\"); return value; } }");

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0007" && d.Message == "CPPSpy could not reconstruct the load");
    }

    [Fact]
    public void Lock_binds_its_body_with_a_warning()
    {
        var script = Bind("public class C { public int f; public void F() { lock (this) { f = 1; } } }");

        Assert.DoesNotContain(script.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(script.Diagnostics, d => d.Code == "SC0008" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Equal(2, Statements(script, "F").Length);
    }

    [Fact]
    public void Using_disposes_a_script_class_resource_in_a_finally()
    {
        var script = Bind("public class R { public void Dispose() { } } public class C { public void F() { using (var r = new R()) { } } }");

        Assert.Empty(script.Diagnostics);
        var block = Assert.IsType<BoundBlock>(Assert.Single(Statements(script, "F")));
        Assert.IsType<BoundTry>(block.Statements[^1]);
    }

    [Fact]
    public void Using_without_dispose_is_reported()
    {
        var script = Bind("public class R { } public class C { public void F() { using (var r = new R()) { } } }");

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1674");
    }
}
