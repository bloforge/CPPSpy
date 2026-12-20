namespace CppSpy.Core.Scripting.Binding;

internal sealed record LValue(CsType Type, BoundExpression? Storage, MethodSymbol? Setter, MethodSymbol? Getter, BoundExpression? Receiver, IReadOnlyList<BoundExpression> Indices);
