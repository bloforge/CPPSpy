namespace CppSpy.Core.Scripting.Syntax;

public sealed record ConditionalExpression(TextSpan Span, Expression Condition, Expression WhenTrue, Expression WhenFalse) : Expression(Span);
