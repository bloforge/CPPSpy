using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderPropertyTests
{
    private static BoundScript Bind(string source) =>
        Binder.Bind(SyntaxTree.Parse(source), new BindingFixture().Symbols(), new BindOptions());

    private static BoundExpression ReturnValue(BoundScript script, string methodName) =>
        Assert.IsType<BoundReturn>(Assert.Single(script.Methods, m => m.Name == methodName).Body.Statements[^1]).Value!;

    [Fact]
    public void Auto_property_read_binds_to_its_getter()
    {
        var script = Bind("public class Calc { public int Value { get; set; } public int F() { return Value; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Equal(3, script.Methods.Count);
        var call = Assert.IsType<BoundCall>(ReturnValue(script, "F"));
        Assert.Equal("get_Value", call.Method.Name);
        Assert.Equal("Calc", call.Method.ScriptType);
    }

    [Fact]
    public void Auto_property_has_a_backing_field_and_accessor_bodies()
    {
        var script = Bind("public class Calc { public int Value { get; set; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Equal(2, script.Methods.Count);
        Assert.Contains(script.Methods, m => m.Name == "set_Value" && m.Parameters.Count == 1);
        Assert.Single(script.Classes.Single().Fields, f => f.Name == "<Value>k__BackingField");
    }

    [Fact]
    public void Assignment_to_a_property_binds_to_its_setter()
    {
        var script = Bind("public class Calc { public int Value { get; set; } public void F() { Value = 3; } }");

        Assert.Empty(script.Diagnostics);
        var statement = Assert.IsType<BoundExpressionStatement>(script.Methods.Single(m => m.Name == "F").Body.Statements[^1]);
        Assert.IsType<BoundPropertySet>(statement.Expression);
    }

    [Fact]
    public void Explicit_accessor_bodies_are_bound()
    {
        var script = Bind("public class Calc { private int v; public int Value { get { return v; } set { v = value; } } public int F() { return Value; } }");

        Assert.Empty(script.Diagnostics);
        Assert.Equal("get_Value", Assert.IsType<BoundCall>(ReturnValue(script, "F")).Method.Name);
    }

    [Fact]
    public void Member_access_on_another_script_instance_calls_the_getter()
    {
        var script = Bind("public class Calc { public int Value { get; set; } } public class User { public int G(Calc c) { return c.Value; } }");

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script, "G"));
        Assert.Equal("get_Value", call.Method.Name);
        Assert.NotNull(call.Receiver);
    }

    [Fact]
    public void Static_auto_property_reads_without_a_receiver()
    {
        var script = Bind("public class Calc { public static int Count { get; set; } public int F() { return Count; } }");

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script, "F"));
        Assert.Null(call.Receiver);
        Assert.Equal(CallKind.Static, call.Kind);
    }

    [Fact]
    public void Assignment_to_a_getter_only_property_is_rejected()
    {
        var script = Bind("public class Calc { public int Value { get { return 1; } } public void F() { Value = 3; } }");

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0200");
    }

    [Fact]
    public void Property_whose_setter_takes_no_arguments_is_not_a_setter()
    {
        var fixture = new BindingFixture();
        int bogus = fixture.Method(fixture.Player, "ToString", fixture.String, isVirtual: true);
        fixture.Property(fixture.Player, "Speed", -1, bogus);

        var script = Binder.Bind(SyntaxTree.Parse("namespace Game; public class User { public void F(Player p) { p.Speed = 1; } }"), fixture.Symbols(), new BindOptions());

        Assert.NotEmpty(script.Diagnostics);
        Assert.All(script.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact]
    public void Assignment_to_a_setter_only_property_binds_to_its_setter()
    {
        var fixture = new BindingFixture();
        int setter = fixture.Method(fixture.Player, "set_Speed", fixture.Void, false, false, ("value", fixture.Float));
        fixture.Property(fixture.Player, "Speed", -1, setter);

        var script = Binder.Bind(SyntaxTree.Parse("namespace Game; public class User { public void F(Player p) { p.Speed = 1; } }"), fixture.Symbols(), new BindOptions());

        Assert.Empty(script.Diagnostics);
        var statement = Assert.IsType<BoundExpressionStatement>(script.Methods.Single(m => m.Name == "F").Body.Statements[^1]);
        Assert.IsType<BoundPropertySet>(statement.Expression);
    }
}
