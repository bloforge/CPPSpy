using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class ScriptSymbolsMembersTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundReturn ReturnOf(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(script.Methods).Body.Statements[^1]);

    [Fact]
    public void Inherited_property_is_found_through_its_base_class_getter_offset()
    {
        var fixture = new BindingFixture();
        int component = fixture.Class("UnityEngine", "Component", fixture.SystemObject);
        fixture.Method(component, "get_gameObject", fixture.Int);
        int transformGetter = fixture.Method(component, "get_transform", fixture.Int);
        fixture.Property(component, "transform", transformGetter, -1);
        int actor = fixture.Class("Game", "Actor", component);
        fixture.Method(actor, "Tick", fixture.Void);

        var script = Bind("namespace Game; public class Actor { public int Read() { return transform; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var read = Assert.IsType<BoundCall>(ReturnOf(script).Value);
        Assert.Equal(transformGetter, read.Method.MethodIndex);
        Assert.False(read.Method.IsStatic);
    }

    [Fact]
    public void Static_property_is_found_on_a_type_whose_methods_do_not_start_at_zero()
    {
        var fixture = new BindingFixture();
        int time = fixture.Class("UnityEngine", "Time", fixture.SystemObject);
        fixture.Method(time, "get_time", fixture.Float, isStatic: true);
        int deltaGetter = fixture.Method(time, "get_deltaTime", fixture.Float, isStatic: true);
        fixture.Property(time, "deltaTime", deltaGetter, -1);

        var script = Bind("using UnityEngine; public class Pace { public float Step() { return Time.deltaTime; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var read = Assert.IsType<BoundCall>(ReturnOf(script).Value);
        Assert.Equal(deltaGetter, read.Method.MethodIndex);
        Assert.True(read.Method.IsStatic);
    }
}
