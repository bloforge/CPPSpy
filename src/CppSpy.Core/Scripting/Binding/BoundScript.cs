using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundScript(IReadOnlyList<BoundMethod> Methods, IReadOnlyList<BoundClass> Classes, IReadOnlyList<Diagnostic> Diagnostics);
