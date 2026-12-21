using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderOperatorTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    private static BoundExpression ReturnValue(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements)).Value!;

    private static BindingFixture VectorFixture()
    {
        var fixture = new BindingFixture();
        int vector = fixture.Vector3;
        int type = fixture.ClassOf(vector);
        fixture.Method(vector, "op_Equality", fixture.Bool, true, false, ("a", type), ("b", type));
        fixture.Method(vector, "op_Inequality", fixture.Bool, true, false, ("a", type), ("b", type));
        fixture.Method(vector, "op_Multiply", type, true, false, ("v", type), ("s", fixture.Float));
        fixture.Method(vector, "op_Explicit", fixture.Float, true, false, ("v", type));
        return fixture;
    }

    private static (BindingFixture Fixture, int Object, int GameObject) UnityFixture()
    {
        var fixture = new BindingFixture();
        int unityObject = fixture.Class("UnityEngine", "Object", fixture.SystemObject);
        int gameObject = fixture.Class("UnityEngine", "GameObject", unityObject);
        int type = fixture.ClassOf(unityObject);
        fixture.Method(unityObject, "op_Implicit", fixture.Bool, true, false, ("exists", type));
        fixture.Method(unityObject, "op_Equality", fixture.Bool, true, false, ("x", type), ("y", type));
        fixture.Method(unityObject, "op_Inequality", fixture.Bool, true, false, ("x", type), ("y", type));
        return (fixture, unityObject, gameObject);
    }

    [Fact]
    public void Vector3_equality_calls_op_Equality()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public bool F(Vector3 a, Vector3 b) { return a == b; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script));
        Assert.Equal("op_Equality", call.Method.Name);
        Assert.Equal(CallKind.Static, call.Kind);
        Assert.Equal(CsTypeKind.Bool, call.Type.Kind);
    }

    [Fact]
    public void Vector3_inequality_calls_op_Inequality()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public bool F(Vector3 a, Vector3 b) { return a != b; } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.Equal("op_Inequality", Assert.IsType<BoundCall>(ReturnValue(script)).Method.Name);
    }

    [Fact]
    public void Vector3_times_float_calls_op_Multiply()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public Vector3 F(Vector3 a) { return a * 2f; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script));
        Assert.Equal("op_Multiply", call.Method.Name);
        Assert.Equal(2, call.Arguments.Count);
        Assert.Equal(CsTypeKind.Float, call.Arguments[1].Type.Kind);
    }

    [Fact]
    public void Int_literal_is_converted_to_the_float_operand_of_op_Multiply()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public Vector3 F(Vector3 a) { return a * 2; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script));
        Assert.Equal(2f, Assert.IsType<BoundLiteral>(call.Arguments[1]).Value);
    }

    [Fact]
    public void Vector3_subtraction_without_an_operator_is_still_reported()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public Vector3 F(Vector3 a, Vector3 b) { return a - b; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0019");
    }

    [Fact]
    public void Object_in_a_negated_condition_converts_with_op_Implicit()
    {
        var (fixture, _, _) = UnityFixture();
        var script = Bind("using UnityEngine; public class C { public bool F(GameObject go) { return !go; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var negated = Assert.IsType<BoundUnary>(ReturnValue(script));
        var conversion = Assert.IsType<BoundCall>(negated.Operand);
        Assert.Equal("op_Implicit", conversion.Method.Name);
        Assert.Equal(CsTypeKind.Bool, conversion.Type.Kind);
    }

    [Fact]
    public void Object_compared_with_null_calls_op_Equality()
    {
        var (fixture, _, _) = UnityFixture();
        var script = Bind("using UnityEngine; public class C { public bool F(GameObject go) { return go == null; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script));
        Assert.Equal("op_Equality", call.Method.Name);
        Assert.Equal(CsTypeKind.Class, call.Arguments[1].Type.Kind);
    }

    [Fact]
    public void Object_to_bool_without_op_Implicit_is_still_reported()
    {
        var fixture = new BindingFixture();
        fixture.Class("UnityEngine", "Object", fixture.SystemObject);
        fixture.Class("UnityEngine", "GameObject", fixture.SystemObject);
        var script = Bind("using UnityEngine; public class C { public bool F(GameObject go) { return go; } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0029");
    }

    [Fact]
    public void Class_without_an_operator_keeps_reference_equality()
    {
        var fixture = new BindingFixture();
        var script = Bind("namespace Game; public class Player { public bool Same(Player a, Player b) { return a == b; } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.Equal(BinaryOp.ReferenceEqual, Assert.IsType<BoundBinary>(ReturnValue(script)).Op);
    }

    [Fact]
    public void Vector3_to_float_cast_calls_op_Explicit()
    {
        var fixture = VectorFixture();
        var script = Bind("using UnityEngine; public class C { public float F(Vector3 a) { return (float)a; } }", fixture);

        Assert.Empty(script.Diagnostics);
        var call = Assert.IsType<BoundCall>(ReturnValue(script));
        Assert.Equal("op_Explicit", call.Method.Name);
        Assert.Equal(CsTypeKind.Float, call.Type.Kind);
    }
}
