namespace CppSpy.Core.Scripting.Syntax;

public sealed record ElementAccessExpression(TextSpan Span, Expression Target, IReadOnlyList<Argument> Arguments) : Expression(Span);
