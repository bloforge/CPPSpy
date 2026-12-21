using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderQualifiedNestedTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    [Fact]
    public void Qualified_nested_type_is_found_through_a_type_in_the_current_namespace()
    {
        var fixture = new BindingFixture();
        fixture.NestedClass(fixture.Helper, "Outcome", valueType: true);
        var script = Bind("namespace Game; public class C { public void F() { Helper.Outcome e; } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Qualified_nested_type_missing_from_the_game_is_reported()
    {
        var fixture = new BindingFixture();
        var script = Bind("namespace Game; public class C { public void F() { Helper.Outcome e; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0246");
    }
}
