using System.Windows;
using CppSpy.App.Controls;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task HookAsync(ExplorerNode node, HookAction action)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        object? tag = HookTarget(node.Tag);
        switch (action)
        {
            case HookAction.Return when tag is MethodTag returnTag:
                ReturnHook(program, program.Methods[returnTag.Method]);
                break;
            case HookAction.Custom when tag is MethodTag customTag:
                CustomHookAsm(program, program.Methods[customTag.Method]);
                break;
            case HookAction.Edit when tag is MethodTag editTag:
                EditMethodCode(program, program.Methods[editTag.Method]);
                break;
            case HookAction.Lock when tag is PropertyTag propertyTag:
                LockProperty(program, propertyTag);
                break;
            case HookAction.Lock when tag is FieldTag fieldTag:
                await LockFieldAsync(program, fieldTag.Field);
                break;
            case HookAction.Disable when tag is ScriptTag scriptTag:
                DisableScript(program, scriptTag.TypeDef);
                break;
            case HookAction.Disable when tag is TypeTag typeTag:
                DisableScript(program, typeTag.TypeDef);
                break;
            case HookAction.Replace when tag is LiteralTag literalTag:
                ReplaceString(program, literalTag.Index);
                break;
        }
    }

    private static object? HookTarget(object? tag) =>
        tag is Function { Il2CppMethod: >= 0 } function ? new MethodTag(function.Il2CppMethod) : tag;

    private static bool HookApplies(object? tag, HookAction action) => (action, tag) switch
    {
        (HookAction.Return or HookAction.Custom or HookAction.Edit, MethodTag) => true,
        (HookAction.Lock, PropertyTag or FieldTag) => true,
        (HookAction.Disable, ScriptTag or TypeTag) => true,
        (HookAction.Replace, LiteralTag) => true,
        _ => false,
    };

    private bool CanHookSelected(HookAction action) =>
        _ws?.Il2Cpp is not null && Sidebar.SelectedNode is { } node && HookApplies(HookTarget(node.Tag), action);

    private void HookSelected(HookAction action)
    {
        if (Sidebar.SelectedNode is { } node) _ = HookAsync(node, action);
    }

    private void RemoveSelectedHook()
    {
        if (Sidebar.SelectedNode is { } node) RemoveHook(node);
    }

    private bool CanRemoveSelectedHook() => Sidebar.SelectedNode?.Tag is HookTag;

    private void RemoveHook(ExplorerNode node)
    {
        if (_ws is null || node.Tag is not HookTag { Id: var id }) return;
        var result = _ws.RemoveHook(id);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot remove hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch($"removed hook {node.Title}");
    }

    private void ReturnHook(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method)) return;
        string returnType = program.TypeTable.Name(method.Def.ReturnType);
        bool isVoid = returnType == "void";
        string hint = isVoid
            ? "leave empty to skip the method body"
            : $"returns {returnType}: true/false, a whole number, a float or null. Leave empty to skip the body and return the default.";
        var value = InputDialog.Ask(this, "Return value", $"Make {method.Name} return:", returnType == "bool" ? "true" : "", hint);
        if (value is null) return;
        string text = value.Trim();
        if (isVoid && text.Length > 0) { MessageBox.Show(this, "void methods have no value to return; leave it empty to skip the body", "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var bytes = text.Length == 0 ? HookBuilder.DefaultReturn(program, method) : HookBuilder.ReturnValue(program, method, text);
        if (!bytes.IsOk) { MessageBox.Show(this, bytes.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (!Fits(method, bytes.Value!.Length)) return;
        string detail = text.Length == 0 ? "skipped, returns the default" : $"returns {text}";
        CommitHook(HookKind.Method, method.Name, detail, method.Address, new[] { (method.Address, bytes.Value!) }, $"hooked {method.Name}");
    }

    private void CustomHookAsm(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method) || !Fits(method, HookCave.EntrySize) || _ws is null) return;
        string? text = MultilineDialog.Ask(this, "Custom hook (asm)", $"Code that runs instead of {method.Name}:", "",
            "bl {original} calls the original. Save x30 around that call (stp x29, x30, [sp, #-16]! and ldp x29, x30, [sp], #16). {method} is the method address. End with ret.");
        if (text is null) return;
        if (text.Trim().Length == 0) { MessageBox.Show(this, "write some code for the hook", "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var result = _ws.AddCustomHook(method.Address, method.Name, text);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch($"custom hook on {method.Name}");
    }

    private void EditMethodCode(Il2CppProgram program, MethodInfo method)
    {
        if (_ws is null || !CanHook(program, method)) return;
        if (_ws.Image.FunctionAt(method.Address) is not { } function || function.Addr != method.Address || function.Size < 4)
        {
            MessageBox.Show(this, $"cannot tell how long {method.Name} is", "Cannot edit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        int length = (int)(function.Size / 4 * 4);
        if (_ws.IsPatched(method.Address, length))
        {
            MessageBox.Show(this, $"{method.Name} is already hooked or patched; remove that hook first", "Cannot edit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_ws.Image.ReadAt(method.Address, length) is not { } memory) return;
        string text = Arm64Body.Listing(memory.Span, method.Address);
        string hint = $"up to {length / 4} instruction(s). Branch targets are absolute addresses. .inst 0x<hex> writes a raw word. End with ret or a branch.";
        while (true)
        {
            var edited = MultilineDialog.Ask(this, "Edit code", $"Arm64 code for {method.Name}:", text, hint);
            if (edited is null) return;
            text = edited;
            var assembled = Arm64Body.Assemble(text, method.Address);
            if (!assembled.IsOk) { hint = assembled.Error!; continue; }
            if (assembled.Value!.Length > length) { hint = $"the code is {assembled.Value.Length} bytes; {method.Name} has {length}"; continue; }
            CommitHook(HookKind.Code, method.Name, $"edited, {assembled.Value.Length / 4} instruction(s)", method.Address,
                new[] { (method.Address, Arm64Body.Pad(assembled.Value, length)) }, $"edited {method.Name}");
            return;
        }
    }

    private void LockProperty(Il2CppProgram program, PropertyTag tag)
    {
        var property = program.Meta.Properties[tag.Property];
        int start = program.Meta.Types[tag.TypeDef].MethodStart;
        MethodInfo? getter = property.Get >= 0 ? program.Methods[start + property.Get] : null;
        MethodInfo? setter = property.Set >= 0 ? program.Methods[start + property.Set] : null;
        if (getter is null || !CanHook(program, getter)) return;
        string returnType = program.TypeTable.Name(getter.Def.ReturnType);
        var value = InputDialog.Ask(this, "Lock property", $"Always return this from {getter.Name}:", returnType == "bool" ? "true" : "", $"type {returnType}");
        if (value is null) return;
        string text = value.Trim();
        var bytes = HookBuilder.ReturnValue(program, getter, text);
        if (!bytes.IsOk) { MessageBox.Show(this, bytes.Error, "Cannot lock", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (!Fits(getter, bytes.Value!.Length)) return;
        var writes = new List<(ulong Address, byte[] Bytes)> { (getter.Address, bytes.Value!) };
        if (setter is { Address: not 0 } && Shared(program, setter) == 1) writes.Add((setter.Address, BitConverter.GetBytes(0xD65F03C0u)));
        CommitHook(HookKind.Property, getter.Name, $"always {text}", getter.Address, writes, $"locked {getter.Name} to {text}");
    }

    private async Task LockFieldAsync(Il2CppProgram program, int fieldIndex)
    {
        var workspace = _ws;
        if (workspace is null) return;
        if (workspace.CurrentUsages?.HasFieldAccesses != true) await IndexFieldAccessesAsync();
        if (workspace != _ws || workspace.CurrentUsages is not { HasFieldAccesses: true } usages) return;
        string name = program.FieldDisplayName(fieldIndex);
        var value = InputDialog.Ask(this, "Lock field", $"Always read {name} as:", "", "bool, a whole number from -65536 to 65535, a float like 0.5, or null");
        if (value is null) return;
        string text = value.Trim();
        var plan = FieldLock.Plan(workspace.Image, program, usages, fieldIndex, text);
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot lock", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var writes = plan.Value!.Select(patch => (patch.Address, patch.Bytes)).ToList();
        CommitHook(HookKind.Field, name, $"always {text}", (ulong)fieldIndex, writes, $"locked {name} to {text}");
    }

    private void DisableScript(Il2CppProgram program, int typeDef)
    {
        if (_ws is null) return;
        var methods = program.TypeMethods(typeDef).Select(index => program.Methods[index]).Where(HookBuilder.IsStubbable).ToList();
        var safe = methods.Where(method => Shared(program, method) == 1).ToList();
        if (safe.Count == 0) { MessageBox.Show(this, "this class has no methods of its own to stub", "Cannot disable", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string skipped = methods.Count > safe.Count ? $"\n{methods.Count - safe.Count} method(s) share code with other classes and are left alone." : "";
        if (MessageBox.Show(this, $"Stub {safe.Count} method(s) of {program.Types[typeDef].Name} so they do nothing and return defaults?{skipped}", "Disable script", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var writes = new List<(ulong Address, byte[] Bytes)>();
        foreach (var method in safe)
        {
            var bytes = HookBuilder.DefaultReturn(program, method);
            if (!bytes.IsOk || !FitsQuiet(method, bytes.Value!.Length) || _ws.IsPatched(method.Address, bytes.Value!.Length)) continue;
            writes.Add((method.Address, bytes.Value!));
        }
        if (writes.Count == 0) { StatusState.Text = $"nothing to disable in {program.Types[typeDef].Name}"; return; }
        CommitHook(HookKind.Script, program.Types[typeDef].Name, $"stubbed {writes.Count} of {safe.Count} methods", (ulong)typeDef, writes,
            $"disabled {program.Types[typeDef].Name}: stubbed {writes.Count} of {safe.Count} methods");
    }

    private void ReplaceString(Il2CppProgram program, int index)
    {
        if (_ws is null) return;
        string current = program.Meta.GetStringLiteral(index);
        var text = MultilineDialog.Ask(this, "Replace string", $"New text for string #{index}:", current, "Every use of this string literal shows this text instead.");
        if (text is null) return;
        var result = _ws.ReplaceLiteral(index, text);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot replace string", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch($"replaced string #{index}");
    }

    private void CommitHook(HookKind kind, string name, string detail, ulong target, IReadOnlyList<(ulong Address, byte[] Bytes)> writes, string status)
    {
        if (_ws is null) return;
        var result = _ws.ApplyHook(kind, name, detail, target, writes);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch(status);
    }

    private bool CanHook(Il2CppProgram program, MethodInfo method)
    {
        if (method.Address == 0) { MessageBox.Show(this, $"{method.Name} has no code in this build", "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
        int shared = Shared(program, method);
        if (shared <= 1) return true;
        return MessageBox.Show(this, $"{shared} methods share this code. Hooking it changes all of them. Continue?", "Shared code", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private static int Shared(Il2CppProgram program, MethodInfo method) =>
        program.MethodsByAddress.TryGetValue(method.Address, out var list) ? list.Count : 1;

    private bool Fits(MethodInfo method, int length)
    {
        if (FitsQuiet(method, length)) return true;
        MessageBox.Show(this, $"{method.Name} is too short for this hook ({length} bytes needed)", "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private bool FitsQuiet(MethodInfo method, int length) =>
        _ws?.Image.FunctionAt(method.Address) is not { } function || function.Addr != method.Address || function.Size == 0 || function.Size >= (ulong)length;
}
