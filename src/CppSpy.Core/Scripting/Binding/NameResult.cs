namespace CppSpy.Core.Scripting.Binding;

internal sealed record NameResult(BoundExpression? Value, CsType? Type, string? Namespace);
