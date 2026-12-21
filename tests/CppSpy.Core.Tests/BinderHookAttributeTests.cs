using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderHookAttributeTests
{
    private static BoundScript Bind(string source, BindingFixture fixture, BindOptions? options = null) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), options ?? new BindOptions());

    [Fact]
    public void Prefix_attribute_on_hooked_method_sets_prefix_mode()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Prefix] public void Tick() { } }", fixture, new BindOptions(tick));

        Assert.Empty(script.Diagnostics);
        var method = Assert.Single(script.Methods);
        Assert.Equal(tick, Assert.IsType<ExistingMethodTarget>(method.Target).MethodIndex);
        Assert.Equal(HookMode.Prefix, method.Mode);
    }

    [Fact]
    public void Postfix_attribute_without_hook_target_sets_postfix_mode()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Postfix] public void Tick() { } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.Equal(HookMode.Postfix, Assert.Single(script.Methods).Mode);
    }

    [Fact]
    public void Replace_attribute_keeps_original_call_allowed()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Replace] public void Tick() { Original(); } }", fixture, new BindOptions(tick));

        Assert.Empty(script.Diagnostics);
        Assert.Equal(HookMode.Replace, Assert.Single(script.Methods).Mode);
    }

    [Fact]
    public void Accepts_qualified_and_attribute_suffixed_names()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [CppSpy.PostfixAttribute] public void Tick() { } }", fixture);

        Assert.Empty(script.Diagnostics);
        Assert.Equal(HookMode.Postfix, Assert.Single(script.Methods).Mode);
    }

    [Fact]
    public void Prefix_body_cannot_call_original()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Prefix] public void Tick() { Original(); } }", fixture, new BindOptions(tick));

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0002");
    }

    [Fact]
    public void Prefix_on_a_new_class_is_rejected()
    {
        var script = Bind("namespace Mods; public class Helper { [Prefix] public void Run() { } }", new BindingFixture());

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0004");
    }

    [Fact]
    public void Two_hook_attributes_on_one_method_are_rejected()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Prefix, Postfix] public void Tick() { } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0005");
    }

    [Fact]
    public void Only_one_prefix_or_postfix_method_is_allowed()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        fixture.Method(fixture.Player, "Tock", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Prefix] public void Tick() { } [Postfix] public void Tock() { } }", fixture);

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0003");
    }

    [Fact]
    public void Hook_attribute_on_another_method_than_the_hooked_one_is_rejected()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        fixture.Method(fixture.Player, "Tock", fixture.Void, isVirtual: true);
        var script = Bind("namespace Game; public class Player { [Prefix] public void Tock() { } }", fixture, new BindOptions(tick));

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0006");
    }
}
