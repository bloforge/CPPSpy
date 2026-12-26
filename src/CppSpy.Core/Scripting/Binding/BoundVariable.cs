namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundVariable(int Id, string Name, CsType Type, VariableKind Kind, int Index)
{
    public bool ByRef { get; init; }

    public BoundLiteral? Constant { get; init; }
}
