namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundField(string Name, CsType Type, bool IsStatic, int Offset = -1);
