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
    public void Unsupported_placeholder_is_reported_with_its_message()
    {
        var script = Bind("public class C { public void F() { global::CppSpy.Unsupported(\"CPPSpy could not reconstruct the call\"); } }");

        var diagnostic = Assert.Single(script.Diagnostics);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("SC0007", diagnostic.Code);
        Assert.Equal("CPPSpy could not reconstruct the call", diagnostic.Message);
    }
}
