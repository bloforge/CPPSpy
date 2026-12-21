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
        int make = fixture.GenericMethod(fixture.Player, "Make", fixture.ClassOf(fixture.Helper), 1);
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
    public void Generic_method_is_not_chosen_without_type_arguments()
    {
        var script = Bind("namespace Game; public class C { public Helper F(Player p) { return p.Make(); } }", FixtureWithMake(true));

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }
}
