namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundPropertySet(BoundExpression? Receiver, MethodSymbol Setter, BoundExpression Value) : BoundExpression(Value.Type);
