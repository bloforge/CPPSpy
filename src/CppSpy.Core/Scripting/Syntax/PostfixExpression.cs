namespace CppSpy.Core.Scripting.Syntax;

public sealed record PostfixExpression(TextSpan Span, string Operator, Expression Operand) : Expression(Span);
