namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundTypeOf(CsType Operand, CsType Type) : BoundExpression(Type);
