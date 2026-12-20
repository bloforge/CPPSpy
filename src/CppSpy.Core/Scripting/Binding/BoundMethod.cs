using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundMethod(
    string Name,
    MethodTarget Target,
    HookMode Mode,
    bool IsStatic,
    CsType ReturnType,
    IReadOnlyList<BoundVariable> Parameters,
    IReadOnlyList<BoundVariable> Locals,
    BoundBlock Body)
{
    public TextSpan Span { get; init; }
}
