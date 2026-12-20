namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundUnary(UnaryOp Op, BoundExpression Operand, CsType Type) : BoundExpression(Type);
