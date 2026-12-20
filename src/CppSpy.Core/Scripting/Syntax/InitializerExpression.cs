namespace CppSpy.Core.Scripting.Syntax;

public sealed record InitializerExpression(TextSpan Span, IReadOnlyList<Expression> Items) : Expression(Span);
