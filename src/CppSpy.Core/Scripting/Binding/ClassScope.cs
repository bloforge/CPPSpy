using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

internal sealed class ClassScope
{
    public required string Namespace { get; init; }
    public required string FullName { get; init; }
    public required CsType ThisType { get; init; }
    public TypeRef? ThisRef { get; init; }
    public CsType? BaseType { get; set; }
    public List<BoundField> Fields { get; } = new();
    public List<DeclaredMethod> Methods { get; } = new();

    public bool IsNew => ThisRef is null;

    public int Definition => ThisRef?.TypeDef ?? -1;
}
