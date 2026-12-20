namespace CppSpy.Core.Scripting.Binding;

internal sealed class BodyScope
{
    public required CsType ReturnType { get; init; }
    public required bool IsStatic { get; init; }
    public MethodSymbol? Original { get; init; }
    public List<BoundVariable> Locals { get; } = new();
    public List<Dictionary<string, BoundVariable>> Scopes { get; } = new();
    public List<LoopFrame> Loops { get; } = new();
}
