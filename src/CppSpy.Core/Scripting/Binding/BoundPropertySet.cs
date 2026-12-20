namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundPropertySet(BoundExpression? Receiver, MethodSymbol Setter, IReadOnlyList<BoundExpression> Arguments, BoundExpression Value) : BoundExpression(Value.Type);
