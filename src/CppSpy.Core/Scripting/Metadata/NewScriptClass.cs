namespace CppSpy.Core.Scripting.Metadata;

public sealed record NewScriptField(string Name, int TypeIndex, int Offset);

public sealed record NewScriptClass(string ImageName, string Namespace, string Name, int ParentTypeIndex, uint InstanceSize, IReadOnlyList<NewScriptField> Fields);
