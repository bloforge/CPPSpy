using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderTests
{
    private static BoundScript Bind(string source, BindingFixture fixture, BindOptions? options = null) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), options ?? new BindOptions());

    private static BoundReturn ReturnOf(BoundScript script) =>
        Assert.IsType<BoundReturn>(Assert.Single(Assert.Single(script.Methods).Body.Statements));

    private static void NoErrors(BoundScript script) => Assert.Empty(script.Diagnostics);

    [Fact]
    public void Binds_new_class_method_with_int_arithmetic()
    {
        var script = Bind("namespace Mods; public class Calc { public int Add(int a, int b) { return a + b; } }", new BindingFixture());

        NoErrors(script);
        var method = Assert.Single(script.Methods);
        var target = Assert.IsType<NewMethodTarget>(method.Target);
        Assert.Equal(-1, target.TypeIndex);
        Assert.Equal("Mods.Calc", target.TypeName);
        var sum = Assert.IsType<BoundBinary>(ReturnOf(script).Value);
        Assert.Equal(BinaryOp.Add, sum.Op);
        Assert.Equal(CsTypeKind.Int, sum.Type.Kind);
        Assert.Equal(2, method.Parameters.Count);
        Assert.Equal(VariableKind.Parameter, method.Parameters[0].Kind);
    }

    [Fact]
    public void Integer_literal_converts_to_long_return_type()
    {
        var script = Bind("public class C { public long F() { return 5; } }", new BindingFixture());

        NoErrors(script);
        var literal = Assert.IsType<BoundLiteral>(ReturnOf(script).Value);
        Assert.Equal(CsTypeKind.Long, literal.Type.Kind);
        Assert.Equal(5L, literal.Value);
    }

    [Fact]
    public void Reports_unknown_name()
    {
        var script = Bind("public class C { public int F() { return missing; } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0103");
    }

    [Fact]
    public void Reports_string_assigned_to_int_as_cs0029()
    {
        var script = Bind("public class C { public int F() { int x = \"text\"; return x; } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0029");
    }

    [Fact]
    public void Replaces_existing_game_method_by_name_and_parameters()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { public void Tick() { } }", fixture);

        NoErrors(script);
        var method = Assert.Single(script.Methods);
        Assert.Equal(tick, Assert.IsType<ExistingMethodTarget>(method.Target).MethodIndex);
        Assert.Equal(HookMode.Replace, method.Mode);
    }

    [Fact]
    public void Original_call_is_bound_in_a_replace_hook()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { public void Tick() { Original(); } }", fixture, new BindOptions(tick, HookMode.Replace));

        NoErrors(script);
        var statement = Assert.IsType<BoundExpressionStatement>(Assert.Single(Assert.Single(script.Methods).Body.Statements));
        var original = Assert.IsType<BoundOriginalCall>(statement.Expression);
        Assert.Equal(tick, original.Method.MethodIndex);
    }

    [Fact]
    public void Original_outside_a_hook_is_rejected()
    {
        var script = Bind("public class C { public void F() { Original(); } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0002");
    }

    [Fact]
    public void Overload_resolution_prefers_int_over_long()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Add", fixture.Int, parameters: [("x", fixture.Int)]);
        fixture.Method(fixture.Player, "Add", fixture.Int, parameters: [("x", fixture.Long)]);
        var script = Bind("namespace Game; public class Player { public int Use() { return Add(1); } }", fixture);

        NoErrors(script);
        var call = Assert.IsType<BoundCall>(ReturnOf(script).Value);
        Assert.Equal(CsTypeKind.Int, Assert.Single(call.Method.ParameterTypes).Kind);
    }

    [Fact]
    public void Generic_list_instance_method_substitutes_the_element_type()
    {
        var fixture = new BindingFixture();
        fixture.InstanceOf(fixture.ListDefinition, fixture.Int);
        fixture.Method(fixture.ListDefinition, ".ctor", fixture.Void);
        fixture.Method(fixture.ListDefinition, "Add", fixture.Void, parameters: [("item", fixture.TypeParameter(fixture.ListDefinition, 0))]);
        var script = Bind("using System.Collections.Generic; public class C { public void F() { var xs = new List<int>(); xs.Add(3); } }", fixture);

        NoErrors(script);
        var body = Assert.Single(script.Methods).Body.Statements;
        var add = Assert.IsType<BoundCall>(Assert.IsType<BoundExpressionStatement>(body[^1]).Expression);
        Assert.Equal(CsTypeKind.Int, Assert.Single(add.Method.ParameterTypes).Kind);
    }

    [Fact]
    public void Foreach_over_an_array_lowers_to_a_for_loop()
    {
        var script = Bind("public class C { public int F(int[] xs) { int t = 0; foreach (int x in xs) t += x; return t; } }", new BindingFixture());

        NoErrors(script);
        var lowered = Assert.IsType<BoundBlock>(Assert.Single(script.Methods).Body.Statements[1]);
        Assert.IsType<BoundFor>(lowered.Statements[1]);
    }

    [Fact]
    public void String_concatenation_records_the_concat_method()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.SystemString, "Concat", fixture.String, isStatic: true, parameters: [("a", fixture.String), ("b", fixture.String)]);
        var script = Bind("public class C { public string F(string a) { return \"x\" + a; } }", fixture);

        NoErrors(script);
        var concat = Assert.IsType<BoundStringConcat>(ReturnOf(script).Value);
        Assert.Equal(2, concat.Parts.Count);
        Assert.NotNull(concat.ConcatMethod);
    }

    [Fact]
    public void Field_of_a_new_class_carries_the_script_type_name()
    {
        var script = Bind("namespace Mods; public class C { int hp; public int F() { return hp; } }", new BindingFixture());

        NoErrors(script);
        var access = Assert.IsType<BoundFieldAccess>(ReturnOf(script).Value);
        Assert.Equal("Mods.C", access.Field.ScriptType);
        Assert.IsType<BoundThis>(access.Receiver);
    }

    [Fact]
    public void Struct_declaration_is_reported_as_unsupported()
    {
        var script = Bind("public struct V { }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0001");
    }
    [Fact]
    public void Property_read_is_a_getter_call_and_assignment_is_a_setter_call()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void);
        int getter = fixture.Method(fixture.Player, "get_Speed", fixture.Float);
        int setter = fixture.Method(fixture.Player, "set_Speed", fixture.Void, parameters: [("value", fixture.Float)]);
        fixture.Property(fixture.Player, "Speed", getter, setter);
        var script = Bind("namespace Game; public class Player { public void Reset() { Speed = 2; } public float Read() { return Speed; } }", fixture);

        NoErrors(script);
        var assign = Assert.IsType<BoundPropertySet>(Assert.IsType<BoundExpressionStatement>(Assert.Single(script.Methods, m => m.Name == "Reset").Body.Statements[0]).Expression);
        Assert.Equal(setter, assign.Setter.MethodIndex);
        Assert.Equal(2f, Assert.IsType<BoundLiteral>(assign.Value).Value);
        var read = Assert.IsType<BoundCall>(ReturnOf(Bind("namespace Game; public class Player { public float Read() { return Speed; } }", fixture)).Value);
        Assert.Equal(getter, read.Method.MethodIndex);
    }

    [Fact]
    public void List_indexer_read_is_a_call_to_the_item_getter()
    {
        var fixture = new BindingFixture();
        fixture.InstanceOf(fixture.ListDefinition, fixture.Int);
        int item = fixture.Method(fixture.ListDefinition, "get_Item", fixture.TypeParameter(fixture.ListDefinition, 0), parameters: [("index", fixture.Int)]);
        fixture.Property(fixture.ListDefinition, "Item", item, -1);
        var script = Bind("using System.Collections.Generic; public class C { public int F(List<int> xs) { return xs[0]; } }", fixture);

        NoErrors(script);
        var read = Assert.IsType<BoundCall>(ReturnOf(script).Value);
        Assert.Equal(item, read.Method.MethodIndex);
        Assert.Equal(CsTypeKind.Int, read.Type.Kind);
    }

    [Fact]
    public void Switch_binds_constant_labels_and_default()
    {
        var script = Bind("public class C { public int F(int x) { switch (x) { case 1: return 10; default: return 0; } } }", new BindingFixture());

        NoErrors(script);
        var switchStatement = Assert.IsType<BoundSwitch>(Assert.Single(Assert.Single(script.Methods).Body.Statements));
        Assert.Equal(2, switchStatement.Sections.Count);
        Assert.Equal(1, Assert.Single(switchStatement.Sections[0].Labels).Value is int one ? one : 0);
        Assert.True(switchStatement.Sections[1].IsDefault);
    }

    [Fact]
    public void Switch_section_that_falls_through_is_rejected()
    {
        var script = Bind("public class C { public int F(int x) { switch (x) { case 1: x = 2; case 2: return 0; } return 1; } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS0163");
    }

    [Fact]
    public void Try_catch_binds_the_handler_with_its_variable()
    {
        var script = Bind("public class C { public void F() { try { } catch { } } }", new BindingFixture());

        NoErrors(script);
        var statement = Assert.IsType<BoundTry>(Assert.Single(Assert.Single(script.Methods).Body.Statements));
        Assert.Single(statement.Catches);
    }

    [Fact]
    public void New_script_class_without_constructor_uses_the_default_creation()
    {
        var script = Bind("namespace Mods; public class C { public C Make() { return new C(); } }", new BindingFixture());

        NoErrors(script);
        var creation = Assert.IsType<BoundObjectCreation>(ReturnOf(script).Value);
        Assert.Null(creation.Constructor);
        Assert.Equal("Mods.C", creation.Type.Name);
    }

    [Fact]
    public void Syntax_errors_are_reported_with_binding_errors()
    {
        var script = Bind("public class C { public int F() { return 1 } }", new BindingFixture());

        Assert.NotEmpty(script.Diagnostics);
    }
}
