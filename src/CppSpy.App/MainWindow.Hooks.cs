using System.IO;
using System.Text;
using System.Windows;
using CppSpy.App.Controls;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private sealed record HookPlan(string Name, string Detail, ulong Target, List<(ulong Address, byte[] Bytes)> Writes, string Key, string Input);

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
            case HookAction.Scale when tag is MethodTag scaleTag:
                ScaleReturnHook(program, program.Methods[scaleTag.Method]);
                break;
            case HookAction.Argument when tag is MethodTag argumentTag:
                SetArgumentHook(program, program.Methods[argumentTag.Method]);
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
            case HookAction.BlockCalls when tag is MethodTag callsTag:
                BlockCalls(program, program.Methods[callsTag.Method]);
                break;
            case HookAction.Callbacks when tag is ScriptTag callbackScript:
                DisableCallbacks(program, callbackScript.TypeDef);
                break;
            case HookAction.Callbacks when tag is TypeTag callbackType:
                DisableCallbacks(program, callbackType.TypeDef);
                break;
        }
    }

    private static object? HookTarget(object? tag) =>
        tag is Function { Il2CppMethod: >= 0 } function ? new MethodTag(function.Il2CppMethod) : tag;

    private static bool HookApplies(object? tag, HookAction action) => (action, tag) switch
    {
        (HookAction.Return or HookAction.Custom or HookAction.Edit or HookAction.BlockCalls or HookAction.Scale or HookAction.Argument, MethodTag) => true,
        (HookAction.Lock, PropertyTag or FieldTag) => true,
        (HookAction.Disable or HookAction.Callbacks, ScriptTag or TypeTag) => true,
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

    private const int PatternLimit = 500;
    private string _lastPattern = "";

    private async Task HookMethodsByNameAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        string? text = InputDialog.Ask(this, "Hook methods by name", "Method name or pattern:", _lastPattern,
            "* matches any text and ? one character, and case is ignored. Add the class to match it too, as in *.Player.get_Health.",
            validate: input => NamePattern.Parse(input) is { IsOk: false } bad ? bad.Error : null);
        if (text is null || NamePattern.Parse(text) is not { IsOk: true } parsed) return;
        _lastPattern = text.Trim();
        var pattern = parsed.Value!;
        StatusState.Text = $"finding methods that match {_lastPattern}...";
        var matches = await Task.Run(() => program.Methods
            .Where(method => HookBuilder.IsStubbable(method) && pattern.IsMatch(pattern.Qualified ? program.TypeName(method.TypeIndex) : "", method.Name))
            .ToList());
        if (workspace != _ws) return;
        if (matches.Count == 0) { StatusState.Text = $"no methods with code match {_lastPattern}"; return; }
        if (matches.Count > PatternLimit)
        {
            MessageBox.Show(this, $"{matches.Count} methods match {_lastPattern}. Narrow the pattern to {PatternLimit} or fewer.", "Hook methods by name", MessageBoxButton.OK, MessageBoxImage.Information);
            StatusState.Text = "";
            return;
        }

        var preview = new StringBuilder($"{matches.Count} method(s) match {_lastPattern}:\n\n");
        foreach (var method in matches.Take(25))
            preview.AppendLine($"{program.TypeName(method.TypeIndex, full: false)}.{method.Name}  returns {program.TypeTable.Name(method.Def.ReturnType)}");
        if (matches.Count > 25) preview.AppendLine($"and {matches.Count - 25} more");
        preview.Append("\nEach one is hooked to return the value you type next. Methods that share code with other methods are skipped.");
        if (MessageBox.Show(this, preview.ToString(), "Hook methods by name", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { StatusState.Text = ""; return; }

        bool allBool = matches.All(method => program.TypeTable.Name(method.Def.ReturnType) == "bool");
        var value = InputDialog.Ask(this, "Hook methods by name", $"Make the {matches.Count} method(s) return:", allBool ? "true" : "",
            "true/false, a number, an enum member or null. Leave empty to skip each body and return its default. Methods whose return type cannot take the value are skipped.");
        if (value is null) { StatusState.Text = ""; return; }

        int applied = 0, shared = 0;
        var failures = new List<string>();
        using (workspace.BeginHookBatch())
        {
            foreach (var method in matches)
            {
                if (Shared(program, method) > 1) { shared++; continue; }
                ReplaceExisting(HookKind.Method, method.Address);
                var plan = PlanReturn(program, method, value.Trim());
                var result = plan.IsOk
                    ? workspace.ApplyHook(HookKind.Method, plan.Value!.Name, plan.Value.Detail, plan.Value.Target, plan.Value.Writes, plan.Value.Key, plan.Value.Input)
                    : Result<HookRecord>.Fail(plan.Error!);
                if (result.IsOk) applied++;
                else failures.Add($"{method.Name}: {result.Error}");
            }
        }
        Sidebar.RefreshHooks();
        string skipped = shared > 0 ? $", {shared} skipped because their code is shared" : "";
        AfterPatch($"hooked {applied} of {matches.Count} method(s) matching {_lastPattern}{skipped}");
        if (failures.Count == 0) return;
        var report = new StringBuilder($"{applied} of {matches.Count} method(s) were hooked. These were not:\n\n");
        foreach (string failure in failures.Take(25)) report.AppendLine(failure);
        if (failures.Count > 25) report.AppendLine($"and {failures.Count - 25} more");
        MessageBox.Show(this, report.ToString(), "Hook methods by name", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ToggleHook(ExplorerNode node)
    {
        if (_ws is null || node.Tag is not HookTag { Id: var id, Disabled: var disabled }) return;
        var result = _ws.SetHookEnabled(id, disabled);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot change hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch($"turned {node.Title} {(disabled ? "on" : "off")}");
    }

    private void OpenHookTarget(int id)
    {
        if (_ws?.Hooks().FirstOrDefault(hook => hook.Id == id) is not { } hook) return;
        var program = _ws.Il2Cpp;
        switch (hook.Kind)
        {
            case HookKind.Method or HookKind.Custom or HookKind.Scale or HookKind.Argument or HookKind.Code or HookKind.Property or HookKind.Calls:
                NavigateTo(hook.Target);
                break;
            case HookKind.Script or HookKind.Callbacks:
                OpenType((int)hook.Target);
                break;
            case HookKind.Field when program is not null:
                OpenType(program.Index.FieldOwner((int)hook.Target), field: (int)hook.Target);
                break;
            case HookKind.Literal:
                _ = GoToStringUseAsync((int)hook.Target);
                break;
            case HookKind.CSharp:
                OpenCSharpHook(hook);
                break;
        }
    }

    private void ReturnHook(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method)) return;
        bool isVoid = program.TypeTable.Name(method.Def.ReturnType) == "void";
        string hint = isVoid ? HookBuilder.Hint(program, method) : HookBuilder.Hint(program, method) + ". Leave empty to skip the body and return the default.";
        string initial = _ws?.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Method && hook.Target == method.Address) is { } existing ? existing.Input
            : program.TypeTable.Name(method.Def.ReturnType) == "bool" ? "true" : "";
        var value = InputDialog.Ask(this, "Return value", $"Make {method.Name} return:", initial, hint);
        if (value is null) return;
        ReplaceExisting(HookKind.Method, method.Address);
        var plan = PlanReturn(program, method, value.Trim());
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CommitHook(HookKind.Method, plan.Value!, $"hooked {method.Name}");
    }

    private Result<HookPlan> PlanReturn(Il2CppProgram program, MethodInfo method, string text)
    {
        if (method.Address == 0) return Result<HookPlan>.Fail($"{method.Name} has no code in this build");
        var bytes = text.Length == 0 ? HookBuilder.DefaultReturn(program, method) : HookBuilder.ReturnValue(program, method, text);
        if (!bytes.IsOk) return Result<HookPlan>.Fail(bytes.Error!);
        if (!FitsQuiet(method, bytes.Value!.Length)) return Result<HookPlan>.Fail($"{method.Name} is too short for this hook ({bytes.Value.Length} bytes needed)");
        string detail = text.Length == 0 ? "skipped, returns the default" : $"returns {text}";
        return Result<HookPlan>.Ok(new HookPlan(method.Name, detail, method.Address, new() { (method.Address, bytes.Value!) }, new HookKeys(program).Method(method), text));
    }

    private void CustomHookAsm(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method) || !Fits(method, HookCave.EntrySize) || _ws is null) return;
        const string template = "stp x29, x30, [sp, #-16]!\nbl {original}\nldp x29, x30, [sp], #16\nret";
        string initial = _ws.Hooks().FirstOrDefault(hook => IsCustomAsm(hook) && hook.Target == method.Address) is { } existing ? existing.Input : template;
        string hint = "bl {original} calls the original. Save x30 around that call (stp x29, x30, [sp, #-16]! and ldp x29, x30, [sp], #16). {method} is the method address. End with ret.";
        CodeEditorDialog.Edit(this, "Custom hook (asm)", $"Code that runs instead of {method.Name}:", hint, initial, template,
            text => CheckCustomHook(method, text), text => ApplyCustomHook(program, method, text));
    }

    private bool IsCustomAsm(HookRecord hook) =>
        hook.Kind == HookKind.Custom && _ws is not null && !_ws.CustomHooks().Any(custom => custom.Method == hook.Target && custom.Replace);

    private Result<string> CheckCustomHook(MethodInfo method, string text)
    {
        if (_ws is null) return Result<string>.Fail("nothing is open");
        if (text.Trim().Length == 0) return Result<string>.Fail("write some code for the hook");
        if (_ws.Image.ReadAt(method.Address, HookCave.EntrySize) is not { } original) return Result<string>.Fail($"0x{method.Address:X} is not mapped in the file");
        var built = HookCave.Build(_ws.Image, new CustomHook(0, method.Address, method.Name, text, original.ToArray()));
        return built.IsOk ? Result<string>.Ok("ready to hook") : Result<string>.Fail(built.Error!);
    }

    private Result<string> ApplyCustomHook(Il2CppProgram program, MethodInfo method, string text)
    {
        if (_ws is null) return Result<string>.Fail("nothing is open");
        var check = CheckCustomHook(method, text);
        if (!check.IsOk) return check;
        ReplaceExisting(HookKind.Custom, method.Address);
        var result = _ws.AddCustomHook(method.Address, method.Name, text, new HookKeys(program).Method(method));
        if (!result.IsOk) return Result<string>.Fail(result.Error!);
        Sidebar.RefreshHooks();
        AfterPatch($"custom hook on {method.Name}");
        return Result<string>.Ok("hooked");
    }

    private sealed record GeneratedHook(string Text, string Detail);

    private void ScaleReturnHook(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method) || _ws is null) return;
        string initial = _ws.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Scale && hook.Target == method.Address) is { } existing ? existing.Input : "2";
        var factor = InputDialog.Ask(this, "Multiply return value", $"Multiply what {method.Name} returns by:", initial,
            "A number such as 2, 1.5 or 0.5. int and long returns take whole numbers and one over a whole number, such as 0.5 or 0.25. float and double returns take any number.");
        if (factor is null) return;
        ApplyGeneratedHook(program, method, HookKind.Scale, factor.Trim());
    }

    private void SetArgumentHook(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method) || _ws is null) return;
        var position = InputDialog.Ask(this, "Set argument", $"Parameter of {method.Name} to set:", "0",
            "Numbered from 0. Instance methods do not count this, so the first real parameter is 0.",
            validate: input => int.TryParse(input.Trim(), out _) ? null : "enter a parameter number");
        if (position is null || !int.TryParse(position.Trim(), out int index)) return;
        var value = InputDialog.Ask(this, "Set argument", $"Always pass parameter {index} of {method.Name} as:", "",
            "bool, a whole number, a float like 0.5, an enum member or null.");
        if (value is null) return;
        ApplyGeneratedHook(program, method, HookKind.Argument, HookAsm.ArgumentInput(index, value.Trim()));
    }

    private void ApplyGeneratedHook(Il2CppProgram program, MethodInfo method, HookKind kind, string input)
    {
        if (_ws is null) return;
        var plan = PlanGenerated(program, method, kind, input);
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        ReplaceExisting(kind, method.Address);
        var result = _ws.AddGeneratedHook(kind, method.Address, method.Name, plan.Value!.Text, plan.Value.Detail, new HookKeys(program).Method(method), input);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch($"{(kind == HookKind.Scale ? "multiply return value" : "set argument")} on {method.Name}");
    }

    private static Result<GeneratedHook> PlanGenerated(Il2CppProgram program, MethodInfo method, HookKind kind, string input)
    {
        if (method.Address == 0) return Result<GeneratedHook>.Fail($"{method.Name} has no code in this build");
        if (kind == HookKind.Scale)
        {
            var scaled = HookAsm.ScaleReturn(program, method, input);
            return scaled.IsOk ? Result<GeneratedHook>.Ok(new GeneratedHook(scaled.Value!, $"returns its value times {input}")) : Result<GeneratedHook>.Fail(scaled.Error!);
        }
        var split = HookAsm.SplitArgument(input);
        if (!split.IsOk) return Result<GeneratedHook>.Fail(split.Error!);
        var (index, value) = split.Value!;
        var argument = HookAsm.SetArgument(program, method, index, value);
        return argument.IsOk ? Result<GeneratedHook>.Ok(new GeneratedHook(argument.Value!, $"parameter {index} is {value}")) : Result<GeneratedHook>.Fail(argument.Error!);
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
        var existing = _ws.Hooks().FirstOrDefault(hook => hook.Target == method.Address && IsCodeEdit(hook));
        if (existing is null && _ws.IsPatched(method.Address, length))
        {
            MessageBox.Show(this, $"{method.Name} is already hooked or patched; remove that hook first", "Cannot edit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (OriginalBytes(method.Address, length) is not { } original) return;
        string text = Arm64Body.Listing(original, method.Address);
        string initial = existing?.Input ?? text;
        string hint = $"up to {length / 4} instruction(s) in place. Longer code is placed in new space, up to {HookCave.SlotSize / 4} instructions. Labels work as name: on their own line, and // starts a comment. .inst 0x<hex> writes a raw word.";
        CodeEditorDialog.Edit(this, "Edit code", $"Arm64 code for {method.Name}:", hint, initial, text,
            edited => CheckMethodCode(method, length, original, edited), edited => ApplyMethodCode(method, length, original, edited, existing));
    }

    private bool IsCodeEdit(HookRecord hook) =>
        hook.Kind == HookKind.Code || hook.Kind == HookKind.Custom && _ws is not null && _ws.CustomHooks().Any(custom => custom.Method == hook.Target && custom.Replace);

    private byte[]? OriginalBytes(ulong address, int length)
    {
        if (_ws is null || _ws.Image.ReadAt(address, length) is not { } current) return null;
        var bytes = current.ToArray();
        if (_ws.Image.VaddrToOffset(address) is not { } start) return bytes;
        foreach (var patch in _ws.Image.Patches)
        {
            long from = Math.Max(patch.Offset, (long)start), to = Math.Min(patch.Offset + patch.Original.Length, (long)start + length);
            if (from >= to) continue;
            Array.Copy(patch.Original, from - patch.Offset, bytes, from - (long)start, to - from);
        }
        return bytes;
    }

    private Result<string> CheckMethodCode(MethodInfo method, int length, byte[] original, string text)
    {
        if (_ws is null) return Result<string>.Fail("nothing is open");
        var assembled = Arm64Body.Assemble(text, method.Address);
        if (!assembled.IsOk) return Result<string>.Fail(assembled.Error!);
        int count = assembled.Value!.Length / 4;
        string note = count != length / 4 && Arm64Body.HasRegisterJump(original) ? "; this method jumps through a register (br), so a jump table may point at old positions" : "";
        if (assembled.Value.Length <= length) return Result<string>.Ok($"fits: {count} of {length / 4} instructions{note}");
        if (length < HookCave.EntrySize) return Result<string>.Fail($"{method.Name} is {length} bytes, too short for the {HookCave.EntrySize}-byte jump to new space");
        var placed = HookCave.Build(_ws.Image, new CustomHook(0, method.Address, method.Name, text, new byte[HookCave.EntrySize], true));
        return placed.IsOk
            ? Result<string>.Ok($"longer than the method: will be placed in new space ({count} of {HookCave.SlotSize / 4} instructions){note}")
            : Result<string>.Fail(placed.Error!);
    }

    private Result<string> ApplyMethodCode(MethodInfo method, int length, byte[] original, string text, HookRecord? existing)
    {
        if (_ws is null) return Result<string>.Fail("nothing is open");
        var check = CheckMethodCode(method, length, original, text);
        if (!check.IsOk) return check;
        var assembled = Arm64Body.Assemble(text, method.Address).Value!;
        bool restoresOriginal = assembled.Length <= length && Arm64Body.Pad(assembled, length).AsSpan().SequenceEqual(original);
        if (restoresOriginal && existing is null) return Result<string>.Ok("no change");
        if (existing is not null) _ws.RemoveHook(existing.Id);
        if (restoresOriginal)
        {
            Sidebar.RefreshHooks();
            AfterPatch($"restored the original code of {method.Name}");
            return Result<string>.Ok("restored");
        }
        var placed = PlaceEdit(method, length, text, assembled);
        if (!placed.IsOk)
        {
            if (existing is null) return Result<string>.Fail(placed.Error!);
            return Result<string>.Fail(RestoreEdit(method, length, existing) is var restored && restored.IsOk
                ? $"{placed.Error}; the earlier edit was put back"
                : $"{placed.Error}; the earlier edit could not be put back: {restored.Error}");
        }
        Sidebar.RefreshHooks();
        AfterPatch(assembled.Length <= length ? $"edited {method.Name}" : $"edited {method.Name}, code placed in new space");
        return Result<string>.Ok("edited");
    }

    private Result<HookRecord> PlaceEdit(MethodInfo method, int length, string text, byte[] assembled)
    {
        if (_ws is null) return Result<HookRecord>.Fail("nothing is open");
        if (assembled.Length > length) return _ws.AddCustomHook(method.Address, method.Name, text, "", replace: true);
        return _ws.ApplyHook(HookKind.Code, method.Name, $"edited, {assembled.Length / 4} instruction(s)", method.Address,
            new[] { (method.Address, Arm64Body.Pad(assembled, length)) }, "", text);
    }

    private Result<HookRecord> RestoreEdit(MethodInfo method, int length, HookRecord previous)
    {
        if (_ws is null) return Result<HookRecord>.Fail("nothing is open");
        var assembled = Arm64Body.Assemble(previous.Input, method.Address);
        if (!assembled.IsOk) return Result<HookRecord>.Fail(assembled.Error!);
        var restored = PlaceEdit(method, length, previous.Input, assembled.Value!);
        if (!restored.IsOk || !previous.Disabled) return restored;
        var off = _ws.SetHookEnabled(restored.Value!.Id, false);
        return off.IsOk ? restored : Result<HookRecord>.Fail(off.Error!);
    }

    private void LockProperty(Il2CppProgram program, PropertyTag tag)
    {
        var property = program.Meta.Properties[tag.Property];
        int start = program.Meta.Types[tag.TypeDef].MethodStart;
        MethodInfo? getter = property.Get >= 0 ? program.Methods[start + property.Get] : null;
        if (getter is null) { MessageBox.Show(this, "this property has no getter to lock", "Cannot lock", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (!CanHook(program, getter)) return;
        string initial = _ws?.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Property && hook.Target == getter.Address) is { } existing ? existing.Input
            : program.TypeTable.Name(getter.Def.ReturnType) == "bool" ? "true" : "";
        var value = InputDialog.Ask(this, "Lock property", $"Always return this from {getter.Name}:", initial, HookBuilder.Hint(program, getter));
        if (value is null) return;
        ReplaceExisting(HookKind.Property, getter.Address);
        var plan = PlanProperty(program, tag.TypeDef, tag.Property, value.Trim());
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot lock", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CommitHook(HookKind.Property, plan.Value!, $"locked {getter.Name} to {value.Trim()}");
    }

    private Result<HookPlan> PlanProperty(Il2CppProgram program, int typeDef, int propertyIndex, string text)
    {
        var property = program.Meta.Properties[propertyIndex];
        int start = program.Meta.Types[typeDef].MethodStart;
        MethodInfo? getter = property.Get >= 0 ? program.Methods[start + property.Get] : null;
        MethodInfo? setter = property.Set >= 0 ? program.Methods[start + property.Set] : null;
        if (getter is null || getter.Address == 0) return Result<HookPlan>.Fail("the property has no getter with code");
        var bytes = HookBuilder.ReturnValue(program, getter, text);
        if (!bytes.IsOk) return Result<HookPlan>.Fail(bytes.Error!);
        if (!FitsQuiet(getter, bytes.Value!.Length)) return Result<HookPlan>.Fail($"{getter.Name} is too short for this hook");
        var writes = new List<(ulong Address, byte[] Bytes)> { (getter.Address, bytes.Value!) };
        if (setter is { Address: not 0 } && setter.Address != getter.Address && Shared(program, setter) == 1 && _ws?.IsPatched(setter.Address, 4) != true)
            writes.Add((setter.Address, BitConverter.GetBytes(0xD65F03C0u)));
        string detail = writes.Count > 1 ? $"always {text}, setter ignored" : $"always {text}";
        return Result<HookPlan>.Ok(new HookPlan(getter.Name, detail, getter.Address, writes, new HookKeys(program).Property(typeDef, propertyIndex), text));
    }

    private async Task LockFieldAsync(Il2CppProgram program, int fieldIndex)
    {
        var workspace = _ws;
        if (workspace is null) return;
        if (workspace.CurrentUsages?.HasFieldAccesses != true) await IndexFieldAccessesAsync();
        if (workspace != _ws || workspace.CurrentUsages is not { HasFieldAccesses: true } usages) return;
        string name = program.FieldDisplayName(fieldIndex);
        string initial = workspace.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Field && hook.Target == (ulong)fieldIndex) is { } existing ? existing.Input : "";
        var value = InputDialog.Ask(this, "Lock field", $"Always read {name} as:", initial, "bool, a whole number from -65536 to 65535, a float like 0.5, or null");
        if (value is null) return;
        ReplaceExisting(HookKind.Field, (ulong)fieldIndex);
        var plan = PlanField(program, usages, fieldIndex, value.Trim());
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot lock", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CommitHook(HookKind.Field, plan.Value!, $"locked {name} to {value.Trim()}");
    }

    private Result<HookPlan> PlanField(Il2CppProgram program, UsageIndex usages, int fieldIndex, string text)
    {
        if (_ws is null) return Result<HookPlan>.Fail("nothing is open");
        var planned = FieldLock.Plan(_ws.Image, program, usages, fieldIndex, text);
        if (!planned.IsOk) return Result<HookPlan>.Fail(planned.Error!);
        var free = planned.Value!.Patches.Where(patch => !_ws.IsPatched(patch.Address, patch.Bytes.Length)).ToList();
        if (free.Count == 0) return Result<HookPlan>.Fail("every access to this field is already patched by another hook");
        int reads = free.Count(patch => !patch.IsWrite), writes = free.Count - reads;
        string detail = $"always {text}, {reads} read(s) and {writes} write(s) changed";
        if (planned.Value!.PairLoads > 0) detail += $", {planned.Value.PairLoads} paired load(s) left unchanged";
        return Result<HookPlan>.Ok(new HookPlan(program.FieldDisplayName(fieldIndex), detail, (ulong)fieldIndex,
            free.Select(patch => (patch.Address, patch.Bytes)).ToList(), new HookKeys(program).Field(fieldIndex), text));
    }

    private void DisableScript(Il2CppProgram program, int typeDef)
    {
        if (_ws is null) return;
        var methods = program.TypeMethods(typeDef).Select(index => program.Methods[index]).Where(HookBuilder.IsStubbable).ToList();
        var safe = methods.Where(method => Shared(program, method) == 1).ToList();
        if (safe.Count == 0) { MessageBox.Show(this, "this class has no methods of its own to stub", "Cannot disable", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        string skipped = methods.Count > safe.Count ? $"\n{methods.Count - safe.Count} method(s) share code with other classes and are left alone." : "";
        if (MessageBox.Show(this, $"Stub {safe.Count} method(s) of {program.Types[typeDef].Name} so they do nothing and return defaults?{skipped}", "Disable script", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var plan = PlanScript(program, typeDef);
        if (!plan.IsOk) { StatusState.Text = plan.Error!; return; }
        CommitHook(HookKind.Script, plan.Value!, $"disabled {program.Types[typeDef].Name}: {plan.Value!.Detail}");
    }

    private Result<HookPlan> PlanScript(Il2CppProgram program, int typeDef)
    {
        if (_ws is null) return Result<HookPlan>.Fail("nothing is open");
        var safe = program.TypeMethods(typeDef).Select(index => program.Methods[index]).Where(HookBuilder.IsStubbable).Where(method => Shared(program, method) == 1).ToList();
        var writes = new List<(ulong Address, byte[] Bytes)>();
        foreach (var method in safe)
        {
            var bytes = HookBuilder.DefaultReturn(program, method);
            if (!bytes.IsOk || !FitsQuiet(method, bytes.Value!.Length) || _ws.IsPatched(method.Address, bytes.Value!.Length)) continue;
            writes.Add((method.Address, bytes.Value!));
        }
        if (writes.Count == 0) return Result<HookPlan>.Fail($"nothing to disable in {program.Types[typeDef].Name}");
        return Result<HookPlan>.Ok(new HookPlan(program.Types[typeDef].Name, $"stubbed {writes.Count} of {safe.Count} methods", (ulong)typeDef, writes, new HookKeys(program).Type(typeDef), ""));
    }

    private void BlockCalls(Il2CppProgram program, MethodInfo method)
    {
        if (!CanHook(program, method)) return;
        string initial = _ws?.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Calls && hook.Target == method.Address) is { } existing ? existing.Input : "";
        string hint = HookBuilder.Hint(program, method) + ". Each call is replaced by one instruction, so whole numbers must be from -65536 to 65535. Leave empty for the default. The method itself is not changed.";
        var value = InputDialog.Ask(this, "Block calls", $"Calls to {method.Name} return:", initial, hint);
        if (value is null) return;
        ReplaceExisting(HookKind.Calls, method.Address);
        var plan = PlanCalls(program, method, value.Trim());
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot block calls", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CommitHook(HookKind.Calls, plan.Value!, $"blocked calls to {method.Name}: {plan.Value!.Detail}");
    }

    private Result<HookPlan> PlanCalls(Il2CppProgram program, MethodInfo method, string text)
    {
        if (_ws is null) return Result<HookPlan>.Fail("nothing is open");
        if (method.Address == 0) return Result<HookPlan>.Fail($"{method.Name} has no code in this build");
        string value = text.Length == 0 ? HookBuilder.DefaultValue(program, method) : text;
        var word = HookBuilder.CallReplacement(program, method, value);
        if (!word.IsOk) return Result<HookPlan>.Fail(word.Error!);
        var (calls, tailCalls) = CallBlock.Find(_ws.Image, method.Address);
        bool skipped = value.Length == 0;
        var free = calls.Where(address => !_ws.IsPatched(address, 4)).ToList();
        var freeTails = skipped ? tailCalls.Where(address => !_ws.IsPatched(address, 4)).ToList() : new List<ulong>();
        if (free.Count == 0 && freeTails.Count == 0)
            return Result<HookPlan>.Fail(calls.Count + tailCalls.Count > 0 ? "every call to this method is already patched by another hook" : $"no direct calls to {method.Name} were found");
        string result = skipped ? "calls skipped" : $"calls return {value}";
        string tails = skipped
            ? (freeTails.Count > 0 ? $", {freeTails.Count} tail call(s) skipped" : "")
            : (tailCalls.Count > 0 ? $", {tailCalls.Count} tail call(s) left alone" : "");
        var bytes = BitConverter.GetBytes(word.Value);
        var returns = BitConverter.GetBytes(CallBlock.Ret);
        var writes = free.Select(address => (address, bytes)).Concat(freeTails.Select(address => (address, returns))).ToList();
        return Result<HookPlan>.Ok(new HookPlan(method.Name, $"{result}, {free.Count} call site(s){tails}", method.Address,
            writes, new HookKeys(program).Method(method), text));
    }

    private Result<HookPlan> PlanCSharp(Il2CppProgram program, MethodInfo method, string source)
    {
        if (_ws is null) return Result<HookPlan>.Fail("nothing is open");
        if (method.Address == 0) return Result<HookPlan>.Fail($"{method.Name} has no code in this build");
        var checkedScript = _ws.CheckScript(method.Address, source);
        if (!checkedScript.IsOk) return Result<HookPlan>.Fail(checkedScript.Error!);
        return Result<HookPlan>.Ok(new HookPlan(method.Name, "compiled C# hook", method.Address, new(), new HookKeys(program).Method(method), source));
    }

    private void DisableCallbacks(Il2CppProgram program, int typeDef)
    {
        if (_ws is null) return;
        string initial = _ws.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.Callbacks && hook.Target == (ulong)typeDef) is { } existing ? existing.Input : UnityCallbacks.PerFrame;
        var value = InputDialog.Ask(this, "Disable Unity callbacks", $"Callbacks of {program.Types[typeDef].Name} to stop:", initial,
            "comma-separated Unity message names, such as Update, FixedUpdate, OnTriggerEnter or Start. Each one found does nothing and returns a default.");
        if (value is null) return;
        ReplaceExisting(HookKind.Callbacks, (ulong)typeDef);
        var plan = PlanCallbacks(program, typeDef, value);
        if (!plan.IsOk) { MessageBox.Show(this, plan.Error, "Cannot disable callbacks", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CommitHook(HookKind.Callbacks, plan.Value!, $"{program.Types[typeDef].Name}: {plan.Value!.Detail}");
    }

    private Result<HookPlan> PlanCallbacks(Il2CppProgram program, int typeDef, string text)
    {
        if (_ws is null) return Result<HookPlan>.Fail("nothing is open");
        var names = UnityCallbacks.Parse(text);
        if (!names.IsOk) return Result<HookPlan>.Fail(names.Error!);
        var matches = program.TypeMethods(typeDef).Select(index => program.Methods[index])
            .Where(method => names.Value!.Contains(method.Name) && HookBuilder.IsStubbable(method) && Shared(program, method) == 1).ToList();
        var writes = new List<(ulong Address, byte[] Bytes)>();
        var stopped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var method in matches)
        {
            var bytes = HookBuilder.DefaultReturn(program, method);
            if (!bytes.IsOk || !FitsQuiet(method, bytes.Value!.Length) || _ws.IsPatched(method.Address, bytes.Value!.Length)) continue;
            writes.Add((method.Address, bytes.Value!));
            stopped.Add(method.Name);
        }
        string normalized = UnityCallbacks.Normalize(names.Value!);
        if (writes.Count == 0) return Result<HookPlan>.Fail($"{program.Types[typeDef].Name} has none of these callbacks with code of its own: {normalized}");
        return Result<HookPlan>.Ok(new HookPlan(program.Types[typeDef].Name, $"stopped {string.Join(", ", stopped)}", (ulong)typeDef, writes, new HookKeys(program).Type(typeDef), normalized));
    }

    private void ReplaceString(Il2CppProgram program, int index)
    {
        if (_ws is null) return;
        string current = program.Meta.GetStringLiteral(index);
        var text = MultilineDialog.Ask(this, "Replace string", $"New text for string #{index}:", current, "Every use of this string literal shows this text instead. Put back the original text to remove the replacement.");
        if (text is null) return;
        var result = _ws.ReplaceLiteral(index, text);
        Sidebar.RefreshHooks();
        if (!result.IsOk) { StatusState.Text = result.Error!; return; }
        AfterPatch($"replaced string #{index}");
    }

    private void ReplaceExisting(HookKind kind, ulong target)
    {
        if (_ws?.Hooks().FirstOrDefault(hook => hook.Kind == kind && hook.Target == target) is { } existing) _ws.RemoveHook(existing.Id);
    }

    private void CommitHook(HookKind kind, HookPlan plan, string status)
    {
        if (_ws is null) return;
        var result = _ws.ApplyHook(kind, plan.Name, plan.Detail, plan.Target, plan.Writes, plan.Key, plan.Input);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot hook", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshHooks();
        AfterPatch(status);
    }

    private void SaveHooks()
    {
        if (_ws is null) return;
        var dialog = new SaveFileDialog { Title = "Save hooks", Filter = "CPPSpy hooks (*.hooks.json)|*.hooks.json|All files (*.*)|*.*", FileName = "game.hooks.json" };
        if (dialog.ShowDialog(this) != true) return;
        var result = _ws.SaveHookPack(dialog.FileName);
        StatusState.Text = result.IsOk ? $"saved {result.Value} hook(s) to {Path.GetFileName(dialog.FileName)}" : result.Error!;
    }

    private async Task LoadHooksAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFileDialog { Title = "Load hooks", Filter = "CPPSpy hooks (*.hooks.json)|*.hooks.json|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        var loaded = Workspace.LoadHookPack(dialog.FileName);
        if (!loaded.IsOk) { MessageBox.Show(this, loaded.Error, "Cannot load hooks", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var workspace = _ws;
        if (loaded.Value!.Any(entry => entry.Kind == HookKind.Field) && workspace.CurrentUsages?.HasFieldAccesses != true) await IndexFieldAccessesAsync();
        if (workspace != _ws) return;

        var keys = new HookKeys(program);
        int applied = 0;
        var failures = new List<string>();
        using (workspace.BeginHookBatch())
        {
            foreach (var entry in loaded.Value!)
            {
                var outcome = ApplyPackEntry(program, keys, entry);
                if (outcome.IsOk) applied++;
                else failures.Add($"{entry.Name}: {outcome.Error}");
            }
        }
        Sidebar.RefreshHooks();
        AfterPatch($"loaded {applied} of {loaded.Value!.Count} hook(s)");
        if (failures.Count == 0) return;
        var report = new StringBuilder($"{applied} of {loaded.Value!.Count} hook(s) were applied. These were not:\n\n");
        foreach (string failure in failures.Take(25)) report.AppendLine(failure);
        if (failures.Count > 25) report.AppendLine($"and {failures.Count - 25} more");
        MessageBox.Show(this, report.ToString(), "Load hooks", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private Result<bool> ApplyPackEntry(Il2CppProgram program, HookKeys keys, HookPackEntry entry)
    {
        if (_ws is null) return Result<bool>.Fail("nothing is open");
        var previous = entry.Key.Length == 0 || entry.Kind is HookKind.Code ? null : _ws.Hooks().FirstOrDefault(hook => hook.Kind == entry.Kind && hook.Key == entry.Key);
        if (previous is not null) _ws.RemoveHook(previous.Id);
        var result = ApplyNewPackEntry(program, keys, entry);
        if (result.IsOk || previous is null) return result;
        var restored = ApplyNewPackEntry(program, keys, new HookPackEntry(previous.Kind, previous.Key, previous.Name, previous.Input, Workspace.IsClassScript(previous)));
        if (restored.IsOk && previous.Disabled && _ws.Hooks().FirstOrDefault(hook => hook.Kind == previous.Kind && hook.Key == previous.Key) is { } back) _ws.SetHookEnabled(back.Id, false);
        return Result<bool>.Fail(restored.IsOk ? $"{result.Error}; the earlier hook was put back" : $"{result.Error}; the earlier hook could not be put back: {restored.Error}");
    }

    private Result<bool> ApplyNewPackEntry(Il2CppProgram program, HookKeys keys, HookPackEntry entry)
    {
        if (_ws is null) return Result<bool>.Fail("nothing is open");
        switch (entry.Kind)
        {
            case HookKind.Custom:
                if (keys.FindMethod(entry.Key) is not { } customMethod) return Result<bool>.Fail("method not found in this build");
                var method = program.Methods[customMethod];
                if (method.Address == 0) return Result<bool>.Fail("the method has no code in this build");
                var custom = _ws.AddCustomHook(method.Address, method.Name, entry.Input, entry.Key);
                return custom.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(custom.Error!);
            case HookKind.Scale or HookKind.Argument:
                if (keys.FindMethod(entry.Key) is not { } generatedMethod) return Result<bool>.Fail("method not found in this build");
                var generatedTarget = program.Methods[generatedMethod];
                var generated = PlanGenerated(program, generatedTarget, entry.Kind, entry.Input);
                if (!generated.IsOk) return Result<bool>.Fail(generated.Error!);
                var added = _ws.AddGeneratedHook(entry.Kind, generatedTarget.Address, generatedTarget.Name, generated.Value!.Text, generated.Value.Detail, entry.Key, entry.Input);
                return added.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(added.Error!);
            case HookKind.Literal:
                if (keys.FindLiteral(entry.Key) is not { } literal) return Result<bool>.Fail("string not found in this build");
                var replaced = _ws.ReplaceLiteral(literal, entry.Input);
                return replaced.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(replaced.Error!);
            case HookKind.CSharp when entry.ClassScript:
                if (keys.FindMethod(entry.Key) is not { } classMethod) return Result<bool>.Fail("method not found in this build");
                var recovered = RecoverScriptText(_ws, program, program.Methods[classMethod].TypeIndex);
                if (!recovered.IsOk) return Result<bool>.Fail(recovered.Error!);
                var classApplied = _ws.ApplyClassScript(entry.Name, entry.Input, recovered.Value!);
                return classApplied.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(classApplied.Error!);
            case HookKind.CSharp when !entry.Key.Contains('('):
                var scriptType = _ws.ApplyScript(entry.Name.Length > 0 ? entry.Name : entry.Key, entry.Key, 0, entry.Input);
                return scriptType.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(scriptType.Error!);
            case HookKind.CSharp:
                if (keys.FindMethod(entry.Key) is not { } scriptMethod) return Result<bool>.Fail("method not found in this build");
                var scripted = _ws.ApplyScript(program.Methods[scriptMethod].Name, entry.Key, program.Methods[scriptMethod].Address, entry.Input);
                return scripted.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(scripted.Error!);
        }
        var plan = PlanPackEntry(program, keys, entry);
        if (!plan.IsOk) return Result<bool>.Fail(plan.Error!);
        var result = _ws.ApplyHook(entry.Kind, plan.Value!.Name, plan.Value.Detail, plan.Value.Target, plan.Value.Writes, plan.Value.Key, plan.Value.Input);
        return result.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(result.Error!);
    }

    private Result<HookPlan> PlanPackEntry(Il2CppProgram program, HookKeys keys, HookPackEntry entry)
    {
        switch (entry.Kind)
        {
            case HookKind.Method:
                if (keys.FindMethod(entry.Key) is not { } returnMethod) return Result<HookPlan>.Fail("method not found in this build");
                return PlanReturn(program, program.Methods[returnMethod], entry.Input);
            case HookKind.Property:
                if (keys.FindProperty(entry.Key) is not { } property) return Result<HookPlan>.Fail("property not found in this build");
                return PlanProperty(program, property.TypeDef, property.Property, entry.Input);
            case HookKind.Field:
                if (keys.FindField(entry.Key) is not { } field) return Result<HookPlan>.Fail("field not found in this build");
                if (_ws?.CurrentUsages is not { HasFieldAccesses: true } usages) return Result<HookPlan>.Fail("field reads and writes are not indexed");
                return PlanField(program, usages, field, entry.Input);
            case HookKind.Script:
                if (keys.FindType(entry.Key) is not { } typeDef) return Result<HookPlan>.Fail("class not found in this build");
                return PlanScript(program, typeDef);
            case HookKind.Callbacks:
                if (keys.FindType(entry.Key) is not { } callbackType) return Result<HookPlan>.Fail("class not found in this build");
                return PlanCallbacks(program, callbackType, entry.Input);
            case HookKind.Calls:
                if (keys.FindMethod(entry.Key) is not { } calledMethod) return Result<HookPlan>.Fail("method not found in this build");
                return PlanCalls(program, program.Methods[calledMethod], entry.Input);
            case HookKind.CSharp:
                if (keys.FindMethod(entry.Key) is not { } scriptedMethod) return Result<HookPlan>.Fail("method not found in this build");
                return PlanCSharp(program, program.Methods[scriptedMethod], entry.Input);
            default:
                return Result<HookPlan>.Fail("edited code is tied to the build it was made for");
        }
    }

    private Result<bool> CheckPackEntry(Il2CppProgram program, HookKeys keys, HookPackEntry entry)
    {
        switch (entry.Kind)
        {
            case HookKind.Custom:
                if (keys.FindMethod(entry.Key) is not { } customMethod) return Result<bool>.Fail("method not found in this build");
                return program.Methods[customMethod].Address == 0 ? Result<bool>.Fail("the method has no code in this build") : Result<bool>.Ok(true);
            case HookKind.Scale or HookKind.Argument:
                if (keys.FindMethod(entry.Key) is not { } checkMethod) return Result<bool>.Fail("method not found in this build");
                var checkPlan = PlanGenerated(program, program.Methods[checkMethod], entry.Kind, entry.Input);
                return checkPlan.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(checkPlan.Error!);
            case HookKind.Literal:
                return keys.FindLiteral(entry.Key) is null ? Result<bool>.Fail("string not found in this build") : Result<bool>.Ok(true);
            case HookKind.CSharp when !entry.Key.Contains('('):
                return CheckCSharpSource(program, entry.Input);
            default:
                var plan = PlanPackEntry(program, keys, entry);
                return plan.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(plan.Error!);
        }
    }

    private Result<bool> CheckCSharpSource(Il2CppProgram program, string source)
    {
        if (_ws is null) return Result<bool>.Fail("nothing is open");
        var compiled = ScriptCompiler.Compile(program, _ws.Image, source);
        if (!compiled.IsOk) return Result<bool>.Fail(compiled.Error!);
        var error = compiled.Value!.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return error is null ? Result<bool>.Ok(true) : Result<bool>.Fail(error.Message);
    }

    private void CheckHookFile()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFileDialog { Title = "Check hooks", Filter = "CPPSpy hooks (*.hooks.json)|*.hooks.json|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        var loaded = Workspace.LoadHookPack(dialog.FileName);
        if (!loaded.IsOk) { MessageBox.Show(this, loaded.Error, "Cannot check hooks", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var keys = new HookKeys(program);
        var failures = new List<string>();
        var existing = _ws.Hooks().Where(hook => hook.Key.Length > 0).Select(hook => (hook.Kind, hook.Key)).ToHashSet();
        int replaced = 0;
        foreach (var entry in loaded.Value!)
        {
            if (entry.Kind != HookKind.Code && existing.Contains((entry.Kind, entry.Key))) { replaced++; continue; }
            var check = CheckPackEntry(program, keys, entry);
            if (!check.IsOk) failures.Add($"{entry.Name}: {check.Error}");
        }
        int total = loaded.Value!.Count;
        int applicable = total - failures.Count;
        var report = new StringBuilder($"{applicable} of {total} hook(s) would apply to this build. Nothing in the project was changed.\n\n");
        foreach (string failure in failures.Take(25)) report.AppendLine(failure);
        if (failures.Count > 25) report.AppendLine($"and {failures.Count - 25} more");
        if (replaced > 0) report.AppendLine($"{replaced} of them would replace a hook the project already has; their new values were not checked");
        report.AppendLine().Append("Custom asm and string edits are only checked for their target. Code that does not fit, or a target already patched, is reported when the file is loaded.");
        StatusState.Text = $"{applicable} of {total} hook(s) would apply to this build";
        MessageBox.Show(this, report.ToString(), "Check hooks", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ExportHookedFiles()
    {
        if (_ws is null) return;
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the hooked game files" };
        if (dialog.ShowDialog(this) != true) return;
        var result = _ws.ExportHookedFiles(dialog.FolderName);
        StatusState.Text = result.IsOk
            ? $"exported {string.Join(" and ", result.Value!.Select(Path.GetFileName))} with {_ws.Hooks().Count} hook(s)"
            : result.Error!;
    }

    private void ExportFridaScript()
    {
        if (_ws is null) return;
        var dialog = new SaveFileDialog { Title = "Export Frida script", Filter = "JavaScript (*.js)|*.js|All files (*.*)|*.*", FileName = "cppspy-hooks.js" };
        if (dialog.ShowDialog(this) != true) return;
        var result = _ws.ExportFridaScript(dialog.FileName);
        StatusState.Text = result.IsOk ? $"wrote {result.Value} hook(s) to {Path.GetFileName(dialog.FileName)}" : result.Error!;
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
