namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptTypeSpec(
    string Name,
    string Namespace,
    int ByvalTypeIndex,
    int ParentIndex,
    uint Flags,
    IReadOnlyList<ScriptFieldSpec> Fields,
    IReadOnlyList<ScriptMethodSpec> Methods);
