namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundArrayCreation(CsType Type, BoundExpression? Length, IReadOnlyList<BoundExpression> Elements) : BoundExpression(Type);
