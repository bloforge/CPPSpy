namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundLiteral(CsType Type, object? Value) : BoundExpression(Type);
