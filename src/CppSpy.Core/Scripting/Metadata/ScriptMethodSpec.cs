namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptMethodSpec(string Name, int ReturnTypeIndex, ushort Flags, IReadOnlyList<ScriptParameterSpec> Parameters);
