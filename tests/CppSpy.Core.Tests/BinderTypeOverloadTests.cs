using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderTypeOverloadTests
{
    private sealed record Unity(BindingFixture Fixture, int Object, int Component, int Body, int Rigidbody, int Type, int Container, int GenericGet);

    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static Unity UnityFixture(bool withGenericInstance = false)
    {
        var fixture = new BindingFixture();
        int unityObject = fixture.Class("UnityEngine", "Object", fixture.SystemObject);
        int component = fixture.Class("UnityEngine", "Component", unityObject);
        int body = fixture.Class("Game", "Body", component);
        int rigidbody = fixture.Class("UnityEngine", "Rigidbody", component);
        int type = fixture.Class("System", "Type", fixture.SystemObject);
        int container = fixture.GenericContainer(1);
        int genericGet = fixture.GenericMethod(component, "GetComponent", fixture.MethodTypeParameter(container, 0), container);
        fixture.Method(component, "GetComponent", fixture.ClassOf(component), false, false, ("type", fixture.ClassOf(type)));
        if (withGenericInstance) fixture.GenericInstance(genericGet, rigidbody);
        return new Unity(fixture, unityObject, component, body, rigidbody, type, container, genericGet);
    }

    private static BoundExpression ReturnedValue(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements)).Value!;

    private const string GetRigidbody = "using UnityEngine; namespace Game; public class C { public Rigidbody F(Body b) { return b.GetComponent<Rigidbody>(); } }";

    [Fact]
    public void Generic_call_without_a_binary_instance_binds_to_the_type_overload()
    {
        var unity = UnityFixture();
        var script = Bind(GetRigidbody, unity.Fixture);

        Assert.Empty(script.Diagnostics);
        var cast = Assert.IsType<BoundConversion>(ReturnedValue(script));
        Assert.Equal(ConversionKind.Cast, cast.Kind);
        var call = Assert.IsType<BoundCall>(cast.Operand);
        Assert.Equal("GetComponent", call.Method.Name);
        Assert.Null(call.Method.GenericInstance);
        Assert.IsType<BoundTypeOf>(Assert.Single(call.Arguments));
    }

    [Fact]
    public void Unqualified_generic_call_binds_the_type_overload_on_this()
    {
        var unity = UnityFixture();
        var script = Bind("using UnityEngine; namespace Game; public class Body { public Rigidbody F() { return GetComponent<Rigidbody>(); } }", unity.Fixture);

        Assert.Empty(script.Diagnostics);
        var cast = Assert.IsType<BoundConversion>(ReturnedValue(script));
        var call = Assert.IsType<BoundCall>(cast.Operand);
        Assert.Equal("GetComponent", call.Method.Name);
        Assert.IsType<BoundThis>(call.Receiver);
    }

    [Fact]
    public void Generic_call_with_a_binary_instance_keeps_the_instance()
    {
        var unity = UnityFixture(withGenericInstance: true);
        var script = Bind(GetRigidbody, unity.Fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnedValue(script));
        Assert.NotNull(call.Method.GenericInstance);
    }

    [Fact]
    public void Generic_call_with_the_wrong_number_of_type_arguments_is_not_rewritten()
    {
        var unity = UnityFixture();
        var script = Bind("using UnityEngine; namespace Game; public class C { public Rigidbody F(Body b) { return b.GetComponent<Rigidbody, Rigidbody>(); } }", unity.Fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Generic_call_without_a_type_overload_in_the_binary_is_reported()
    {
        var unity = UnityFixture();
        int container = unity.Fixture.GenericContainer(1);
        unity.Fixture.GenericMethod(unity.Component, "GetComponentInParent", unity.Fixture.MethodTypeParameter(container, 0), container);
        var script = Bind("using UnityEngine; namespace Game; public class C { public Rigidbody F(Body b) { return b.GetComponentInParent<Rigidbody>(); } }", unity.Fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Array_returning_generic_call_is_not_rewritten()
    {
        var unity = UnityFixture();
        int container = unity.Fixture.GenericContainer(1);
        unity.Fixture.GenericMethod(unity.Component, "GetComponents", unity.Fixture.ArrayOf(unity.Fixture.MethodTypeParameter(container, 0)), container);
        unity.Fixture.Method(unity.Component, "GetComponents", unity.Fixture.ArrayOf(unity.Fixture.ClassOf(unity.Component)), false, false, ("type", unity.Fixture.ClassOf(unity.Type)));
        var script = Bind("using UnityEngine; namespace Game; public class C { public Rigidbody[] F(Body b) { return b.GetComponents<Rigidbody>(); } }", unity.Fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Generic_call_on_a_game_type_is_not_rewritten()
    {
        var unity = UnityFixture();
        int container = unity.Fixture.GenericContainer(1);
        unity.Fixture.GenericMethod(unity.Body, "Load", unity.Fixture.MethodTypeParameter(container, 0), container);
        unity.Fixture.Method(unity.Body, "Load", unity.Fixture.ClassOf(unity.Body), false, false, ("type", unity.Fixture.ClassOf(unity.Type)));
        var script = Bind("using UnityEngine; namespace Game; public class C { public Rigidbody F(Body b) { return b.Load<Rigidbody>(); } }", unity.Fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Static_unity_generic_call_binds_the_type_as_a_argument_and_casts_the_result()
    {
        var unity = UnityFixture();
        int resources = unity.Fixture.Class("UnityEngine", "Resources", unity.Fixture.SystemObject);
        int container = unity.Fixture.GenericContainer(1);
        unity.Fixture.GenericMethod(resources, "Load", unity.Fixture.MethodTypeParameter(container, 0), container, ("path", unity.Fixture.String));
        unity.Fixture.Method(resources, "Load", unity.Fixture.ClassOf(unity.Object), true, false, ("path", unity.Fixture.String), ("systemTypeInstance", unity.Fixture.ClassOf(unity.Type)));
        var script = Bind("using UnityEngine; namespace Game; public class C { public Rigidbody F() { return Resources.Load<Rigidbody>(\"x\"); } }", unity.Fixture);

        Assert.Empty(script.Diagnostics);
        var cast = Assert.IsType<BoundConversion>(ReturnedValue(script));
        var call = Assert.IsType<BoundCall>(cast.Operand);
        Assert.Equal("Load", call.Method.Name);
        Assert.Null(call.Receiver);
        Assert.Equal(2, call.Arguments.Count);
        Assert.IsType<BoundTypeOf>(call.Arguments[1]);
    }
}
