using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Runtime;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

public static class ScriptCompiler
{
    public static Result<CompiledScript> Compile(Il2CppProgram program, BinaryImage image, string source, ScriptCompileOptions? options = null)
    {
        if (ArchGate.Refusal(image, "scripts") is { } refusal) return Result<CompiledScript>.Fail(refusal);
        options ??= new ScriptCompileOptions();
        var tree = SyntaxTree.Parse(source);
        var diagnostics = new List<Diagnostic>(tree.Diagnostics);
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return Result<CompiledScript>.Ok(new CompiledScript([], diagnostics, source, []));

        var bound = Binder.Bind(tree, new ScriptSymbols(program), options.Bind);
        diagnostics.AddRange(bound.Diagnostics);
        if (diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return Result<CompiledScript>.Ok(new CompiledScript([], diagnostics, source, []));

        var runtime = new Il2CppScriptRuntime(program, image);
        var methods = new List<CompiledMethod>();
        var modes = new List<HookMode?>();
        foreach (var method in bound.Methods)
        {
            var emitted = CodeGenerator.Emit(method, runtime, options.Emit);
            if (!emitted.IsOk)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "emit", emitted.Error!, new TextSpan(0, 0)));
                continue;
            }
            methods.Add(emitted.Value!);
            modes.Add(method.Target is ExistingMethodTarget ? method.Mode : null);
        }
        return Result<CompiledScript>.Ok(new CompiledScript(methods, diagnostics, source, modes));
    }
}
