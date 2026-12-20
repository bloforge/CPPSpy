namespace CppSpy.Core.Scripting.Syntax;

public sealed record PrefixExpression(TextSpan Span, string Operator, Expression Operand) : Expression(Span);
