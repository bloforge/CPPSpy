namespace CppSpy.Core.Scripting.Syntax;

public sealed record ParenthesizedExpression(TextSpan Span, Expression Inner) : Expression(Span);
