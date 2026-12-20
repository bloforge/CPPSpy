namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptTypeWrite(int TypeIndex, int ImageIndex, IReadOnlyList<int> FieldIndexes, IReadOnlyList<int> MethodIndexes);
