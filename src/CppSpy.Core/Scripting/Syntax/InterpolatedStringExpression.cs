namespace CppSpy.Core.Scripting.Syntax;

public sealed record InterpolatedStringExpression(TextSpan Span, IReadOnlyList<Expression> Parts) : Expression(Span);
