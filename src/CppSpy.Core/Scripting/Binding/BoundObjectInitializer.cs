namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundObjectInitializer(BoundExpression Creation, BoundVariable Temp, IReadOnlyList<BoundExpression> Assignments) : BoundExpression(Creation.Type);
