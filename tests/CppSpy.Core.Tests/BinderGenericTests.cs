using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderGenericTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BindingFixture FixtureWithMake(bool withInstance)
    {
        var fixture = new BindingFixture();
        int make = fixture.GenericMethod(fixture.Player, "Make", fixture.ClassOf(fixture.Helper), fixture.GenericContainer(1));
        if (withInstance) fixture.GenericInstance(make, fixture.Helper);
        return fixture;
    }

    private static BoundCall ReturnedCall(BoundScript script) =>
        Assert.IsType<BoundCall>(Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements)).Value);

    [Fact]
    public void Explicit_generic_method_call_binds_to_the_existing_instance()
    {
        var script = Bind("namespace Game; public class C { public Helper F(Player p) { return p.Make<Helper>(); } }", FixtureWithMake(true));

        Assert.Empty(script.Diagnostics);
        var call = ReturnedCall(script);
        Assert.Equal("Make", call.Method.Name);
        Assert.NotNull(call.Method.GenericInstance);
    }

    [Fact]
    public void Explicit_generic_method_without_a_binary_instance_is_reported()
    {
        var script = Bind("namespace Game; public class C { public Helper F(Player p) { return p.Make<Helper>(); } }", FixtureWithMake(false));

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Wrong_number_of_type_arguments_is_reported()
    {
        var script = Bind("namespace Game; public class C { public Helper F(Player p) { return p.Make<Helper, Helper>(); } }", FixtureWithMake(true));

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Type_argument_is_inferred_from_the_call_arguments()
    {
        var fixture = new BindingFixture();
        int container = fixture.GenericContainer(1);
        int wrap = fixture.GenericMethod(fixture.Player, "Wrap", fixture.ClassOf(fixture.Helper), container, ("value", fixture.MethodTypeParameter(container, 0)));
        fixture.GenericInstance(wrap, fixture.Helper);
        var script = Bind("namespace Game; public class C { public Helper F(Player p, Helper h) { return p.Wrap(h); } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.NotNull(ReturnedCall(script).Method.GenericInstance);
    }

    [Fact]
    public void Inferred_type_without_a_binary_instance_is_reported()
    {
        var fixture = new BindingFixture();
        int container = fixture.GenericContainer(1);
        fixture.GenericMethod(fixture.Player, "Wrap", fixture.ClassOf(fixture.Helper), container, ("value", fixture.MethodTypeParameter(container, 0)));
        var script = Bind("namespace Game; public class C { public Helper F(Player p, Helper h) { return p.Wrap(h); } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Generic_method_is_not_chosen_without_type_arguments()
    {
        var script = Bind("namespace Game; public class C { public Helper F(Player p) { return p.Make(); } }", FixtureWithMake(true));

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Nested_type_of_a_generic_instance_binds_to_its_instance()
    {
        var fixture = new BindingFixture();
        int enumerator = fixture.NestedClass(fixture.ListDefinition, "Enumerator", valueType: true);
        fixture.InstanceOf(fixture.ListDefinition, fixture.ClassOf(fixture.Helper));
        fixture.InstanceOf(enumerator, fixture.ClassOf(fixture.Helper));
        var script = Bind("using System.Collections.Generic; namespace Game; public class C { public void F() { List<Helper>.Enumerator e; } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void Nested_type_of_a_generic_instance_without_a_binary_instance_is_reported()
    {
        var fixture = new BindingFixture();
        fixture.NestedClass(fixture.ListDefinition, "Enumerator", valueType: true);
        fixture.InstanceOf(fixture.ListDefinition, fixture.ClassOf(fixture.Helper));
        var script = Bind("using System.Collections.Generic; namespace Game; public class C { public void F() { List<Helper>.Enumerator e; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0246");
    }
}
