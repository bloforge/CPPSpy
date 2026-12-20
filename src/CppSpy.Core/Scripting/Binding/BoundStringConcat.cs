namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundStringConcat(IReadOnlyList<BoundExpression> Parts, CsType Type) : BoundExpression(Type);
