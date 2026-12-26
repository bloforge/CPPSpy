using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderConstLocalTests
{
    private static BoundScript Bind(string body) =>
        Binder.Bind(SyntaxTree.Parse("namespace Game; public class C { public float F() { " + body + " } }"), new BindingFixture().Symbols(), new BindOptions());

    [Fact]
    public void A_const_local_is_replaced_by_its_value()
    {
        var script = Bind("const float scale = 2; return scale;");

        Assert.Empty(script.Diagnostics);
        var method = Assert.Single(script.Methods);
        var statement = Assert.IsType<BoundReturn>(Assert.Single(method.Body.Statements));
        Assert.Equal(2f, Assert.IsType<BoundLiteral>(statement.Value).Value);
    }

    [Fact]
    public void A_const_local_cannot_be_assigned()
    {
        var script = Bind("const float scale = 2; scale = 3f; return scale;");

        Assert.NotEmpty(script.Diagnostics);
    }

    [Fact]
    public void A_const_local_needs_a_constant_value()
    {
        var script = Bind("float x = 1f; const float scale = x; return scale;");

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0133");
    }
}
