using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderStructTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BindingFixture FixtureWithVectorConstructor()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Vector3, ".ctor", fixture.Void, false, false, ("x", fixture.Float), ("y", fixture.Float), ("z", fixture.Float));
        return fixture;
    }

    [Fact]
    public void Struct_constructor_with_arguments_calls_the_game_constructor()
    {
        var script = Bind("using UnityEngine; public class C { public float F() { var v = new Vector3(1, 2, 3); return v.x; } }", FixtureWithVectorConstructor());

        Assert.Empty(script.Diagnostics);
        var creation = Assert.IsType<BoundObjectCreation>(Assert.IsType<BoundLocalDeclaration>(Assert.Single(Assert.Single(script.Methods).Body.Statements, s => s is BoundLocalDeclaration)).Initializer);
        Assert.NotNull(creation.Constructor);
        Assert.Equal(3, creation.Arguments.Count);
    }

    [Fact]
    public void Struct_method_call_on_a_local_binds_to_the_game_method()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Vector3, "Normalize", fixture.Void);
        var script = Bind("using UnityEngine; public class C { public void F() { var v = new Vector3(); v.Normalize(); } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Struct_field_write_on_a_local_is_accepted()
    {
        var script = Bind("using UnityEngine; public class C { public void F() { var v = new Vector3(); v.x = 2f; } }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Struct_field_read_on_a_property_result_is_accepted()
    {
        var fixture = new BindingFixture();
        int getter = fixture.Method(fixture.Player, "get_position", fixture.ClassOf(fixture.Vector3));
        fixture.Property(fixture.Player, "position", getter, -1);
        var script = Bind("using UnityEngine; namespace Game; public class User { public float F(Player p) { return p.position.x; } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Struct_field_write_on_a_property_result_is_refused()
    {
        var fixture = new BindingFixture();
        int getter = fixture.Method(fixture.Player, "get_position", fixture.ClassOf(fixture.Vector3));
        int setter = fixture.Method(fixture.Player, "set_position", fixture.Void, false, false, ("value", fixture.ClassOf(fixture.Vector3)));
        fixture.Property(fixture.Player, "position", getter, setter);
        var script = Bind("using UnityEngine; namespace Game; public class User { public void F(Player p) { p.position.x = 1f; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1612");
    }

    [Fact]
    public void Struct_method_call_on_a_property_result_is_accepted()
    {
        var fixture = new BindingFixture();
        int getter = fixture.Method(fixture.Player, "get_position", fixture.ClassOf(fixture.Vector3));
        fixture.Property(fixture.Player, "position", getter, -1);
        fixture.Method(fixture.Vector3, "Normalize", fixture.Void);
        var script = Bind("using UnityEngine; namespace Game; public class User { public void F(Player p) { p.position.Normalize(); } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Struct_method_call_on_a_field_is_accepted()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "velocity", fixture.ClassOf(fixture.Vector3));
        fixture.Method(fixture.Vector3, "Normalize", fixture.Void);
        var script = Bind("using UnityEngine; namespace Game; public class User { public void F(Player p) { p.velocity.Normalize(); } }", fixture);

        Assert.Empty(script.Diagnostics);
    }
}
