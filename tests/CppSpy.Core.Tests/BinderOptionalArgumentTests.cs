using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderOptionalArgumentTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundCall FirstCall(BoundScript script)
    {
        var method = script.Methods.Single(m => m.Name == "F");
        var statement = Assert.IsType<BoundExpressionStatement>(method.Body.Statements[^1]);
        return Assert.IsType<BoundCall>(statement.Expression);
    }

    private static BindingFixture FixtureWithMove()
    {
        var fixture = new BindingFixture();
        int move = fixture.Method(fixture.Player, "Move", fixture.Void, false, false, ("speed", fixture.Float), ("run", fixture.Bool), ("target", fixture.ClassOf(fixture.Player)));
        fixture.ParameterDefault(move, 1, 1);
        fixture.ParameterDefault(move, 2);
        return fixture;
    }

    [Fact]
    public void Missing_optional_arguments_take_the_stored_defaults()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(2f); } }", FixtureWithMove());

        Assert.Empty(script.Diagnostics);
        var call = FirstCall(script);
        Assert.Equal(3, call.Arguments.Count);
        Assert.Equal(true, Assert.IsType<BoundLiteral>(call.Arguments[1]).Value);
        Assert.IsType<BoundDefault>(call.Arguments[2]);
    }

    [Fact]
    public void Given_arguments_replace_the_defaults()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(2f, false); } }", FixtureWithMove());

        Assert.Empty(script.Diagnostics);
        Assert.Equal(false, Assert.IsType<BoundLiteral>(FirstCall(script).Arguments[1]).Value);
    }

    [Fact]
    public void A_required_parameter_still_needs_an_argument()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(); } }", FixtureWithMove());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1501");
    }

    [Fact]
    public void An_overload_that_needs_no_defaults_wins()
    {
        var fixture = FixtureWithMove();
        fixture.Method(fixture.Player, "Move", fixture.Void, false, false, ("speed", fixture.Float));
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(2f); } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.Single(FirstCall(script).Arguments);
    }

    [Fact]
    public void Named_arguments_go_to_their_parameters()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(run: false, speed: 3f); } }", FixtureWithMove());

        Assert.Empty(script.Diagnostics);
        var call = FirstCall(script);
        Assert.Equal(3f, Assert.IsType<BoundLiteral>(call.Arguments[0]).Value);
        Assert.Equal(false, Assert.IsType<BoundLiteral>(call.Arguments[1]).Value);
        Assert.IsType<BoundDefault>(call.Arguments[2]);
    }

    [Fact]
    public void A_named_argument_can_skip_an_optional_parameter()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(1f, target: p); } }", FixtureWithMove());

        Assert.Empty(script.Diagnostics);
        var call = FirstCall(script);
        Assert.Equal(true, Assert.IsType<BoundLiteral>(call.Arguments[1]).Value);
        Assert.IsNotType<BoundDefault>(call.Arguments[2]);
    }

    [Fact]
    public void An_unknown_parameter_name_is_reported()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(1f, fast: true); } }", FixtureWithMove());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1739" && d.Message.Contains("fast"));
    }

    [Fact]
    public void A_positional_argument_after_a_named_one_is_refused()
    {
        var script = Bind("namespace Game; public class C { public void F(Player p) { p.Move(run: true, 1f); } }", FixtureWithMove());

        Assert.NotEmpty(script.Diagnostics);
    }

    [Fact]
    public void Script_methods_keep_their_default_values()
    {
        var script = Bind("namespace Game; public class C { void G(int count, float scale = 2) { } public void F() { G(scale: 3f, count: 1); G(4); } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        var method = script.Methods.Single(m => m.Name == "F");
        var named = Assert.IsType<BoundCall>(Assert.IsType<BoundExpressionStatement>(method.Body.Statements[0]).Expression);
        Assert.Equal(1, Assert.IsType<BoundLiteral>(named.Arguments[0]).Value);
        var filled = FirstCall(script);
        Assert.Equal(2f, Assert.IsType<BoundLiteral>(filled.Arguments[1]).Value);
    }

    [Fact]
    public void A_default_value_that_is_not_a_constant_is_reported()
    {
        var script = Bind("namespace Game; public class C { void G(float f = Mathf.Sqrt(4f)) { } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1736");
    }
}
