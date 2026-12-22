using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using CppSpy.App.Controls;
using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Apk;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Metadata;
using CppSpy.Core.Scripting.Patching;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private static readonly string[] HookModes = { "Replace", "Prefix", "Postfix" };
    private static readonly Regex Identifier = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    private void EditScriptNode(ExplorerNode node)
    {
        if (TypeDefOf(node.Tag) is { } typeDef) EditScript(typeDef);
    }

    private void EditScript(int typeDef)
    {
        if (_ws?.Il2Cpp is not { } program || typeDef < 0 || typeDef >= program.Types.Length) return;
        var workspace = _ws;
        string name = TypeTable.StripArity(program.Names.Type(typeDef));
        Task<Result<string>>? decompiled = null;
        Func<Task<Result<string>>> recover = () => decompiled ??= DecompileScriptAsync(workspace, program, typeDef);
        var edit = new ScriptEdit($"edit:{typeDef}", $"{name}.cs", "change method bodies, then apply", () => RecoverScriptAsync(workspace, program, typeDef, recover),
            (text, recovered) => ApplyClassTextAsync(workspace, name, text, recovered), recover);
        OpenScriptEditor(edit, $"edit:{typeDef}");
    }

    private static int? TypeDefOf(object? tag) => tag switch
    {
        TypeTag typeTag => typeTag.TypeDef,
        ScriptTag scriptTag => scriptTag.TypeDef,
        _ => null,
    };

    private static async Task<Result<string>> RecoverScriptAsync(Workspace workspace, Il2CppProgram program, int typeDef, Func<Task<Result<string>>> recover)
    {
        string? saved = SavedClassSource(workspace, program, typeDef);
        var recovered = await recover();
        if (saved is null) return recovered;
        if (!recovered.IsOk) return Result<string>.Ok(saved);
        string baseline = recovered.Value!;
        return Result<string>.Ok(await Task.Run(() => ScriptRestore.Restore(saved, baseline)));
    }

    private static string? SavedClassSource(Workspace workspace, Il2CppProgram program, int typeDef)
    {
        string prefix = new HookKeys(program).Type(typeDef) + "::";
        string owner = program.Types[typeDef].Name + ".";
        return workspace.Hooks().FirstOrDefault(hook => Workspace.IsClassScript(hook) && hook.Key.StartsWith(prefix, StringComparison.Ordinal) && hook.Name.StartsWith(owner, StringComparison.Ordinal))?.Input;
    }

    private static Task<Result<string>> DecompileScriptAsync(Workspace workspace, Il2CppProgram program, int typeDef)
    {
        if (workspace.Decompiler is null) return Task.FromResult(Result<string>.Fail("the decompiler is not ready"));
        return Task.Run(() => RecoverScriptText(workspace, program, typeDef));
    }

    internal static Result<string> RecoverScriptText(Workspace workspace, Il2CppProgram program, int typeDef)
    {
        if (workspace.Decompiler is not { } decompiler) return Result<string>.Fail("the decompiler is not ready");
        var renames = workspace.VariableRenamesFor;
        var localDecompiler = decompiler.Separate();
        localDecompiler.Renames = decompiler.Renames;
        var writer = new CSharpWriter(program, new CSharpOptions
        {
            Annotations = false,
            ShowAccessorMethods = true,
            CompileSafe = true,
            BodyWriter = (method, builder, sourceWriter) => localDecompiler.WriteBody(method, builder, sourceWriter),
            ParameterRenames = renames,
        });
        localDecompiler.BeginDocument(TimeSpan.FromSeconds(60), maxBytes: 96 * 1024);
        try
        {
            localDecompiler.Prepare(typeDef);
            return Result<string>.Ok(writer.WriteType(typeDef).Text);
        }
        finally { localDecompiler.EndDocument(); }
    }

    private void HookCSharpNode(ExplorerNode node)
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Image.IsArm64 != true || HookTarget(node.Tag) is not MethodTag { Method: var index }) return;
        HookCSharp(program, program.Methods[index]);
    }

    private void HookCSharpSelected()
    {
        if (Sidebar.SelectedNode is { } node) HookCSharpNode(node);
    }

    private bool CanHookCSharp() => _ws?.Image.IsArm64 == true && Sidebar.SelectedNode is { } node && HookTarget(node.Tag) is MethodTag;

    private void DeleteScriptNode(ExplorerNode node)
    {
        if (_ws is not { } workspace || workspace.Il2Cpp is not { } program || TypeDefOf(node.Tag) is not { } typeDef) return;
        string name = TypeTable.StripArity(program.Names.Type(typeDef));
        if (MessageBox.Show(this, $"Delete {name}? Its methods will do nothing and return defaults. Its C# script is removed too.", "Delete script",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        string key = new HookKeys(program).Type(typeDef);
        foreach (var hook in workspace.Hooks().Where(hook => hook.Kind == HookKind.CSharp && hook.Key == key).ToList()) workspace.RemoveHook(hook.Id);
        var plan = ScriptRemoval.Plan(workspace.Image, program, typeDef, null, (address, length) => workspace.IsPatched(address, length));
        if (!plan.IsOk) { Sidebar.RefreshHooks(); AfterPatch($"removed the C# script of {name}; {plan.Error}"); return; }
        ReplaceExisting(HookKind.Script, (ulong)typeDef);
        var hookPlan = new HookPlan(name, $"deleted, {plan.Value!.Stopped.Count} method(s) stubbed", (ulong)typeDef, plan.Value.Writes.ToList(), key, "");
        CommitHook(HookKind.Script, hookPlan, $"deleted {name}");
    }

    private async Task SaveToApkAsync()
    {
        if (_ws is not { } workspace || workspace.ArchivePath is not { } source) return;
        var dialog = new SaveFileDialog
        {
            Title = "Save to APK",
            Filter = "Android packages (*.apk)|*.apk",
            FileName = Path.GetFileNameWithoutExtension(source) + "-cppspy.apk",
            InitialDirectory = Path.GetDirectoryName(source),
        };
        if (dialog.ShowDialog(this) != true) return;
        string output = dialog.FileName;
        StatusState.Text = $"saving {Path.GetFileName(output)}...";
        var changes = await Task.Run(workspace.DraftApkChanges());
        if (!changes.IsOk) { StatusState.Text = changes.Error!; return; }
        var saved = await Task.Run(() => ApkSaver.Save(source, output, changes.Value!));
        StatusState.Text = saved.IsOk ? $"saved {Path.GetFileName(output)}" : saved.Error!;
    }

    private void HookCSharp(Il2CppProgram program, MethodInfo method)
    {
        var workspace = _ws;
        if (workspace is null) return;
        if (method.Name is ".ctor" or ".cctor") { StatusState.Text = "constructors cannot be hooked with C# yet"; return; }
        if (program.MethodGenericParams(method).Count > 0) { StatusState.Text = $"{method.Name} is generic and cannot be hooked with C# yet"; return; }
        if (method.Address == 0) { StatusState.Text = $"{method.Name} has no code in this build"; return; }
        var choice = new ListChoiceDialog("Hook with C#", $"Mode for {method.Name}:", HookModes) { Owner = this };
        if (choice.ShowDialog() != true || choice.Selected is not { } modeName) return;
        var mode = Enum.Parse<HookMode>(modeName);

        string key = new HookKeys(program).Method(method);
        string template = HookTemplate(program, method, modeName);
        string className = TypeTable.StripArity(program.Types[method.TypeIndex].Name);
        var edit = new ScriptEdit($"hook:{method.Index}", $"hook {className}.{method.Name}",
            $"{modeName} hook for {method.Name}. The method body is the hook.", () => SavedOrTemplate(workspace, key, template),
            (text, _) => ApplyScriptTextAsync(workspace, method.Name, key, method.Address, text, mode));
        OpenScriptEditor(edit, $"hook:{method.Index}");
    }

    private static Task<Result<string>> SavedOrTemplate(Workspace workspace, string key, string template) =>
        Task.FromResult(Result<string>.Ok(workspace.Hooks().FirstOrDefault(hook => hook.Kind == HookKind.CSharp && hook.Key == key) is { } saved ? saved.Input : template));

    private static string HookTemplate(Il2CppProgram program, MethodInfo method, string mode)
    {
        var type = program.Types[method.TypeIndex];
        var parameters = new List<string>();
        var arguments = new List<string>();
        for (int i = 0; i < method.Def.ParameterCount; i++)
        {
            var parameter = program.Meta.Parameters[method.Def.ParameterStart + i];
            parameters.Add($"{program.TypeTable.Name(parameter.TypeIndex)} arg{i}");
            arguments.Add($"arg{i}");
        }
        string returnType = program.TypeTable.Name(method.Def.ReturnType);
        string call = $"Original({string.Join(", ", arguments)})";
        string body = (mode, returnType) switch
        {
            ("Replace", "void") => $"{call};",
            ("Replace", _) => $"return {call};",
            (_, "void") => "",
            _ => "return default;",
        };
        string indent = type.Namespace.Length > 0 ? "    " : "";
        var lines = new List<string>();
        if (type.Namespace.Length > 0) lines.AddRange(new[] { $"namespace {type.Namespace}", "{" });
        lines.Add($"{indent}public partial class {TypeTable.StripArity(type.Name)}");
        lines.Add($"{indent}{{");
        lines.Add($"{indent}    [{mode}]");
        string modifier = (method.Def.Flags & 0x10) != 0 ? "static " : "";
        string name = program.Names.Method(method.Index);
        lines.Add($"{indent}    public {modifier}{returnType} {name}({string.Join(", ", parameters)})");
        lines.Add($"{indent}    {{");
        if (body.Length > 0) lines.Add($"{indent}        {body}");
        lines.Add($"{indent}    }}");
        lines.Add($"{indent}}}");
        if (type.Namespace.Length > 0) lines.Add("}");
        return string.Join("\n", lines) + "\n";
    }

    private void NewScript()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        string? typed = InputDialog.Ask(this, "New script", "Class name:", "NewScript",
            "A new class. Unity calls its Start and Update methods like any MonoBehaviour.",
            validate: input => Identifier.IsMatch(input.Trim()) ? null : "use letters, digits and underscores, starting with a letter");
        if (typed is null) return;
        string name = typed.Trim();
        if (new HookKeys(program).FindType(name) is not null)
        {
            StatusState.Text = $"{name} already exists in the game, use edit script instead";
            return;
        }
        OpenNewScript(name);
    }

    private void OpenNewScript(string name)
    {
        if (_ws is null) return;
        var workspace = _ws;
        var edit = new ScriptEdit($"new:{name}", $"{name}.cs", "a new class. Applying creates it in the game.",
            () => SavedOrTemplate(workspace, name, NewScriptTemplate(name)), (text, _) => ApplyScriptTextAsync(workspace, name, name, 0, text, HookMode.Replace));
        OpenScriptEditor(edit, $"new:{name}");
    }

    private static string NewScriptTemplate(string name) =>
        $"using UnityEngine;\n\npublic class {name} : MonoBehaviour\n{{\n    public void Start()\n    {{\n    }}\n}}\n";

    private void OpenScriptEditor(ScriptEdit edit, string key)
    {
        if (_ws is null) return;
        var workspace = _ws;
        OpenDoc(key, () =>
        {
            var doc = new ScriptEditorDocument(workspace, edit);
            return (doc, edit.Title);
        }, preview: false);
    }

    private void OpenCSharpHook(HookRecord hook)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var keys = new HookKeys(program);
        if (Workspace.IsClassScript(hook) && keys.FindMethod(hook.Key) is { } method) EditScript(program.Methods[method].TypeIndex);
        else if (hook.Key.Contains('(')) OpenMethodScript(hook);
        else if (keys.FindType(hook.Key) is { } typeDef) EditScript(typeDef);
        else OpenNewScript(hook.Key);
    }

    private void OpenMethodScript(HookRecord hook)
    {
        if (_ws is not { } workspace) return;
        var mode = HookModeOf(hook.Detail);
        var edit = new ScriptEdit($"hook:{hook.Key}", $"hook {hook.Name}", $"{mode} hook for {hook.Name}. The method body is the hook.",
            () => Task.FromResult(Result<string>.Ok(hook.Input)), (text, _) => ApplyScriptTextAsync(workspace, hook.Name, hook.Key, hook.Target, text, mode));
        OpenScriptEditor(edit, $"hook:{hook.Key}");
    }

    private static HookMode HookModeOf(string detail) =>
        detail.Split(',', StringSplitOptions.TrimEntries).Select(part => Enum.TryParse(part, true, out HookMode mode) ? (HookMode?)mode : null).FirstOrDefault(mode => mode is not null) ?? HookMode.Replace;

    private async Task<Result<string>> ApplyScriptTextAsync(Workspace workspace, string name, string key, ulong target, string text, HookMode mode)
    {
        if (ScriptRefusal(workspace) is { } refusal) return Result<string>.Fail(refusal);
        var applied = await ApplyDraftAsync(workspace, name, workspace.DraftScript(name, key, target, text, mode));
        return applied.IsOk ? Result<string>.Ok($"applied {name} ({applied.Value![0].Detail})") : Result<string>.Fail(applied.Error!);
    }

    private async Task<Result<string>> ApplyClassTextAsync(Workspace workspace, string name, string text, string recovered)
    {
        if (ScriptRefusal(workspace) is { } refusal) return Result<string>.Fail(refusal);
        var applied = await ApplyDraftAsync(workspace, name, workspace.DraftClassScript(text, recovered));
        return applied.IsOk ? Result<string>.Ok($"applied {name} ({applied.Value!.Count} method(s) changed)") : Result<string>.Fail(applied.Error!);
    }

    private string? ScriptRefusal(Workspace workspace)
    {
        if (workspace != _ws) return "the open file changed";
        return workspace.Image.IsArm64 ? null : "scripts need an arm64-v8a library";
    }

    private async Task<Result<List<HookRecord>>> ApplyDraftAsync(Workspace workspace, string name, Func<Result<Workspace.ScriptDraft>> compile)
    {
        var draft = await Task.Run(compile);
        if (!draft.IsOk) return Result<List<HookRecord>>.Fail(draft.Error!);
        if (workspace != _ws) return Result<List<HookRecord>>.Fail("the open file changed");
        var applied = workspace.ApplyDraft(draft.Value!);
        if (!applied.IsOk) return applied;
        Sidebar.RefreshHooks();
        AfterPatch($"applied {name}");
        return applied;
    }
}
