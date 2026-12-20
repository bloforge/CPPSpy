namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundAssignment(BoundExpression Target, BoundExpression Value) : BoundExpression(Target.Type);
