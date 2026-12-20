using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptHookTargetTests
{
    private static CompiledMethod Method(MethodTarget target) => new(target, new uint[] { 0xD65F03C0 }, Array.Empty<Fixup>(), 0);

    private static CompiledScript Script(IReadOnlyList<CompiledMethod> methods, params HookMode?[] modes) =>
        new(methods, [], "", modes);

    [Theory]
    [InlineData(HookMode.Replace)]
    [InlineData(HookMode.Prefix)]
    [InlineData(HookMode.Postfix)]
    public void FindsTheHookMethodAndItsMode(HookMode mode)
    {
        var script = Script([Method(new ExistingMethodTarget(7))], mode);

        var found = ScriptHookTarget.Find(script);

        Assert.True(found.IsOk, found.Error);
        Assert.Equal(new ScriptHookChoice(7, mode), found.Value);
    }

    [Fact]
    public void IgnoresHelperMethodsAroundTheHook()
    {
        var script = Script([Method(new NewMethodTarget(3, "Helper", "Count")), Method(new ExistingMethodTarget(9))], null, HookMode.Postfix);

        var found = ScriptHookTarget.Find(script);

        Assert.True(found.IsOk, found.Error);
        Assert.Equal(new ScriptHookChoice(9, HookMode.Postfix), found.Value);
    }

    [Fact]
    public void RefusesAScriptWithoutAHook()
    {
        var found = ScriptHookTarget.Find(Script([Method(new NewMethodTarget(3, "Helper", "Count"))], (HookMode?)null));

        Assert.False(found.IsOk);
        Assert.Equal("the script has no hook method", found.Error);
    }

    [Fact]
    public void RefusesAScriptThatChangesTwoMethods()
    {
        var found = ScriptHookTarget.Find(Script([Method(new ExistingMethodTarget(1)), Method(new ExistingMethodTarget(2))], HookMode.Replace, HookMode.Prefix));

        Assert.False(found.IsOk);
        Assert.Equal("the script changes more than one method", found.Error);
    }

    [Fact]
    public void RefusesAHookOnANewMethodTarget()
    {
        var found = ScriptHookTarget.Find(Script([Method(new NewMethodTarget(3, "Helper", "Count"))], HookMode.Replace));

        Assert.False(found.IsOk);
        Assert.Equal("the script has no hook method", found.Error);
    }
}
