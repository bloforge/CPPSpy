namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptTypeRegistration(int TypeDefIndex, bool IsValueType, ushort Attributes, IReadOnlyList<int> FieldOffsets, uint InstanceSize, uint NativeSize = 0, uint StaticFieldsSize = 0, uint ThreadStaticFieldsSize = 0);
