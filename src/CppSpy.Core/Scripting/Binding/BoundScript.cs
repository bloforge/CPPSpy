namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundScript(IReadOnlyList<BoundMethod> Methods, IReadOnlyList<BoundClass> Classes);
