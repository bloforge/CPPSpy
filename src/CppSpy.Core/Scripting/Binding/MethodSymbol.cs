using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed record MethodSymbol(
    int MethodIndex,
    int DeclaringType,
    string Name,
    bool IsStatic,
    bool IsVirtual,
    bool IsAbstract,
    CsType ReturnType,
    IReadOnlyList<CsType> ParameterTypes,
    IReadOnlyList<bool> ParameterByRef,
    GenericMethodInfo? GenericInstance)
{
    public string? ScriptType { get; init; }

    public int ScriptMethod { get; init; } = -1;

    public IReadOnlyList<string> ParameterNames { get; init; } = [];

    public IReadOnlyList<OptionalValue?> ParameterDefaults { get; init; } = [];
}
