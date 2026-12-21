using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderElementAccessTests
{
    private static BoundScript Bind(string source) =>
        Binder.Bind(SyntaxTree.Parse(source), new BindingFixture().Symbols(), new BindOptions());

    [Fact]
    public void Array_index_of_type_long_is_accepted()
    {
        var script = Bind("public class C { public int F(int[] a, long i) { return a[i]; } }");

        Assert.Empty(script.Diagnostics);
        var element = Assert.IsType<BoundArrayElement>(Assert.IsType<BoundReturn>(Assert.Single(script.Methods).Body.Statements[^1]).Value);
        Assert.Equal(CsTypeKind.Int, element.Index.Type.Kind);
    }

    [Fact]
    public void Array_index_of_type_uint_is_accepted()
    {
        var script = Bind("public class C { public int F(int[] a, uint i) { return a[i]; } }");

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Array_index_of_type_double_is_rejected()
    {
        var script = Bind("public class C { public int F(int[] a, double i) { return a[i]; } }");

        Assert.NotEmpty(script.Diagnostics);
    }
}
