using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderConcatTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BindingFixture FixtureWithConcatAndToString()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.SystemString, "Concat", fixture.String, true, false, ("a", fixture.String), ("b", fixture.String));
        fixture.Method(fixture.SystemInt32, "ToString", fixture.String, false, true);
        return fixture;
    }

    private static BoundExpression ReturnValue(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements)).Value!;

    [Fact]
    public void String_plus_int_converts_the_int_with_tostring()
    {
        var script = Bind("public class C { public string F() { return \"a\" + 1; } }", FixtureWithConcatAndToString());

        Assert.Empty(script.Diagnostics);
        var concat = Assert.IsType<BoundStringConcat>(ReturnValue(script));
        Assert.Equal("Concat", concat.ConcatMethod!.Name);
        Assert.Equal(2, concat.Parts.Count);
        Assert.Equal(ConversionKind.ToString, Assert.IsType<BoundConversion>(concat.Parts[1]).Kind);
        Assert.Equal("ToString", Assert.IsType<BoundConversion>(concat.Parts[1]).ToStringMethod!.Name);
    }

    [Fact]
    public void Chained_concatenation_is_flattened_into_one_node()
    {
        var script = Bind("public class C { public string F() { return \"a\" + \"b\" + \"c\"; } }", FixtureWithConcatAndToString());

        Assert.Empty(script.Diagnostics);
        Assert.Equal(3, Assert.IsType<BoundStringConcat>(ReturnValue(script)).Parts.Count);
    }

    [Fact]
    public void Concatenated_string_can_be_stored_in_a_local()
    {
        var script = Bind("public class C { public string F() { string s = \"a\" + 1; return s; } }", FixtureWithConcatAndToString());

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Missing_tostring_is_reported_instead_of_dropped()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.SystemString, "Concat", fixture.String, true, false, ("a", fixture.String), ("b", fixture.String));
        var script = Bind("public class C { public string F() { return \"a\" + 1; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Missing_string_concat_is_reported()
    {
        var script = Bind("public class C { public string F() { return \"a\" + \"b\"; } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0117");
    }
}
