namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundClass(string Namespace, string Name, CsType? BaseType, IReadOnlyList<BoundField> Fields);
