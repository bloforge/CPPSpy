using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

internal sealed class DeclaredMethod
{
    public required string Name { get; init; }
    public required TextSpan Span { get; init; }
    public required ClassScope Owner { get; init; }
    public required CsType ReturnType { get; init; }
    public required IReadOnlyList<DeclaredParameter> Parameters { get; init; }
    public required MethodTarget Target { get; init; }
    public required HookMode Mode { get; init; }
    public required MethodSymbol Symbol { get; init; }
    public Block? Body { get; init; }

    public bool IsStatic => Symbol.IsStatic;
}
