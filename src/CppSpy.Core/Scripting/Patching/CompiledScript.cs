using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

public sealed record CompiledScript(IReadOnlyList<CompiledMethod> Methods, IReadOnlyList<Diagnostic> Diagnostics, string Source, IReadOnlyList<HookMode?> Modes)
{
    public byte[] Data { get; init; } = [];

    public IReadOnlyList<BoundMethod> BoundMethods { get; init; } = [];

    public IReadOnlyList<BoundClass> Classes { get; init; } = [];

    public bool HasErrors => Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
