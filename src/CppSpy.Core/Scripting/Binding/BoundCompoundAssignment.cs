namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundCompoundAssignment(BinaryOp Op, BoundExpression Target, BoundExpression Value) : BoundExpression(Target.Type);
