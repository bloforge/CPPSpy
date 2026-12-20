namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundTypeTest(BoundExpression Operand, CsType Target) : BoundExpression(CsTypes.Bool);
