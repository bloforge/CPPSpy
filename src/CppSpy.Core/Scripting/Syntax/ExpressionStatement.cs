namespace CppSpy.Core.Scripting.Syntax;

public sealed record ExpressionStatement(TextSpan Span, Expression Expression) : Statement(Span);
