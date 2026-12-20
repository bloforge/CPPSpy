namespace CppSpy.Core.Scripting.Binding;

public sealed record FieldSymbol(int FieldIndex, int DeclaringType, string Name, CsType Type, bool IsStatic, int Offset)
{
    public string? ScriptType { get; init; }
}
