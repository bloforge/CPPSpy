namespace CppSpy.Core.Scripting.Syntax;

public sealed record ThrowExpression(TextSpan Span, Expression Operand) : Expression(Span);
