namespace CppSpy.Core.Scripting.Binding;

public sealed record BoundConversion(BoundExpression Operand, ConversionKind Kind, CsType Type) : BoundExpression(Type);
