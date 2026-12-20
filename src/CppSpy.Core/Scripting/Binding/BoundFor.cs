namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundFor(int Id, IReadOnlyList<BoundStatement> Initializers, BoundExpression? Condition, IReadOnlyList<BoundExpression> Iterators, BoundStatement Body) : BoundStatement;
