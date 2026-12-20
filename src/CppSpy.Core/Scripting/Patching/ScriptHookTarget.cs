using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Patching;

internal sealed record ScriptHookChoice(int MethodIndex, HookMode Mode);

internal static class ScriptHookTarget
{
    public static Result<ScriptHookChoice> Find(CompiledScript script)
    {
        var hooks = script.Modes.Select((mode, index) => (mode, index)).Where(hook => hook.mode is not null).ToList();
        if (hooks.Count == 0) return Result<ScriptHookChoice>.Fail("the script has no hook method");
        if (hooks.Count > 1) return Result<ScriptHookChoice>.Fail("the script changes more than one method");
        var (mode, index) = hooks[0];
        if (index >= script.Methods.Count || script.Methods[index].Target is not ExistingMethodTarget { MethodIndex: var methodIndex })
            return Result<ScriptHookChoice>.Fail("the script has no hook method");
        return Result<ScriptHookChoice>.Ok(new ScriptHookChoice(methodIndex, mode!.Value));
    }
}
