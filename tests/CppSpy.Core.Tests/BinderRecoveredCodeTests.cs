using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderRecoveredCodeTests
{
    private static BoundScript Bind(BindingFixture fixture, string source) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundExpression Returned(BoundScript script)
    {
        Assert.Empty(script.Diagnostics);
        return Assert.IsType<BoundReturn>(Assert.Single(script.Methods).Body.Statements[^1]).Value!;
    }

    [Fact]
    public void A_constant_field_binds_to_its_value()
    {
        var fixture = new BindingFixture();
        fixture.Constant(fixture.Helper, "Speed", fixture.Float, BitConverter.GetBytes(2.5f));

        var value = Returned(Bind(fixture, "using Game; public class C { public float F() { return Helper.Speed; } }"));

        Assert.Equal(2.5f, Assert.IsType<BoundLiteral>(value).Value);
    }

    [Fact]
    public void Code_that_could_not_be_recovered_is_an_error()
    {
        var script = Bind(new BindingFixture(), "public class C { public void F() { throw new global::System.NotSupportedException(\"CPPSpy could not reconstruct raw memory store (8 bytes)\"); } }");

        var error = Assert.Single(script.Diagnostics);
        Assert.Equal("SC0007", error.Code);
        Assert.Contains("raw memory store", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_struct_method_is_called_directly_on_the_value()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Vector3, "ToString", fixture.String, isVirtual: true);

        var call = Assert.IsType<BoundCall>(Returned(Bind(fixture, "using UnityEngine; public class C { public string F(Vector3 v) { return v.ToString(); } }")));

        Assert.Equal(CallKind.Instance, call.Kind);
        Assert.Equal(CsTypeKind.Struct, call.Receiver!.Type.Kind);
    }

    [Fact]
    public void A_cast_uses_an_implicit_operator()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Vector3, "op_Implicit", fixture.Int, isStatic: true, parameters: ("v", fixture.ClassOf(fixture.Vector3)));

        var call = Assert.IsType<BoundCall>(Returned(Bind(fixture, "using UnityEngine; public class C { public int F(Vector3 v) { return (int)v; } }")));

        Assert.Equal("op_Implicit", call.Method.Name);
    }
}
