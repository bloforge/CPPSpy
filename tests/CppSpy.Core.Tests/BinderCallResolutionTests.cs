using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderCallResolutionTests
{
    private const uint ByRefAttribute = 1u << 29;

    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundCall FirstCall(BoundScript script, string methodName)
    {
        var method = script.Methods.Single(m => m.Name == methodName);
        var statement = Assert.IsType<BoundExpressionStatement>(method.Body.Statements[^1]);
        return Assert.IsType<BoundCall>(statement.Expression);
    }

    private static BindingFixture FixtureWithByRefVector3(string methodName)
    {
        var fixture = new BindingFixture();
        int byRefVector = fixture.Typed(fixture.ClassOf(fixture.Vector3), ByRefAttribute);
        fixture.Method(fixture.Player, methodName, fixture.Void, false, false, ("v", byRefVector));
        return fixture;
    }

    [Fact]
    public void Ref_argument_matches_a_by_ref_value_type_parameter_of_an_existing_method()
    {
        var script = Bind("using UnityEngine; namespace Game; public class C { public void F(Player p, Vector3 v) { p.Read(ref v); } }", FixtureWithByRefVector3("Read"));

        Assert.Empty(script.Diagnostics);
        var call = FirstCall(script, "F");
        Assert.Equal("Read", call.Method.Name);
        Assert.True(call.Method.ParameterByRef[0]);
        Assert.IsType<BoundVariableAccess>(call.Arguments[0]);
    }

    [Fact]
    public void Out_argument_matches_a_by_ref_value_type_parameter_of_an_existing_method()
    {
        var script = Bind("using UnityEngine; namespace Game; public class C { public void F(Player p) { Vector3 v; p.Read(out v); } }", FixtureWithByRefVector3("Read"));

        Assert.Empty(script.Diagnostics);
        Assert.True(FirstCall(script, "F").Method.ParameterByRef[0]);
    }

    [Fact]
    public void Declared_out_parameter_matches_the_existing_by_ref_method()
    {
        var fixture = new BindingFixture();
        int read = fixture.Method(fixture.Player, "Read", fixture.Void, false, false, ("v", fixture.Typed(fixture.ClassOf(fixture.Vector3), ByRefAttribute)));
        var script = Bind("using UnityEngine; namespace Game; public class Player { public void Read(out Vector3 v) { } }", fixture);

        Assert.Empty(script.Diagnostics);
        var method = Assert.Single(script.Methods);
        Assert.Equal(read, Assert.IsType<ExistingMethodTarget>(method.Target).MethodIndex);
    }

    [Fact]
    public void Method_group_used_as_a_value_is_refused_precisely()
    {
        var script = Bind("namespace Game; public class C { public void F() { var g = G; } public void G() { } }", new BindingFixture());

        var diagnostic = Assert.Single(script.Diagnostics);
        Assert.Equal("SC0001", diagnostic.Code);
        Assert.Equal("method groups are not supported in scripts yet", diagnostic.Message);
    }

    [Fact]
    public void Value_argument_to_a_by_ref_value_type_parameter_is_still_rejected()
    {
        var script = Bind("using UnityEngine; namespace Game; public class C { public void F(Player p, Vector3 v) { p.Read(v); } }", FixtureWithByRefVector3("Read"));

        Assert.NotEmpty(script.Diagnostics);
    }
}
