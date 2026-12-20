namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundOriginalCall(MethodSymbol Method, IReadOnlyList<BoundExpression> Arguments) : BoundExpression(Method.ReturnType);
