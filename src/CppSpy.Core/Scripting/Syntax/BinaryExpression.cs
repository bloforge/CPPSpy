namespace CppSpy.Core.Scripting.Syntax;

public sealed record BinaryExpression(TextSpan Span, string Operator, Expression Left, Expression Right) : Expression(Span);
