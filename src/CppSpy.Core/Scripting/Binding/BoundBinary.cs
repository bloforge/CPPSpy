namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundBinary(BinaryOp Op, BoundExpression Left, BoundExpression Right, CsType Type) : BoundExpression(Type);
