namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundConditional(BoundExpression Condition, BoundExpression WhenTrue, BoundExpression WhenFalse, CsType Type) : BoundExpression(Type);
