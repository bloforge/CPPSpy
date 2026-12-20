namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundCall(BoundExpression? Receiver, MethodSymbol Method, IReadOnlyList<BoundExpression> Arguments, CallKind Kind) : BoundExpression(Method.ReturnType);
