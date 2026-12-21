namespace CppSpy.Core.Scripting.Metadata;

public sealed record NewScriptField(string Name, int TypeIndex, int Offset, bool IsStatic = false);

public sealed record NewScriptParameter(string Name, int TypeIndex, ScriptArgument Argument);

public sealed record NewScriptMethod(string Name, int ReturnTypeIndex, ushort Flags, IReadOnlyList<NewScriptParameter> Parameters, ulong Code);

public sealed record NewScriptClass(string ImageName, string Namespace, string Name, int ParentTypeIndex, uint InstanceSize, IReadOnlyList<NewScriptField> Fields, IReadOnlyList<NewScriptMethod> Methods, uint StaticFieldsSize = 0);
