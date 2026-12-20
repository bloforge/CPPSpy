namespace CppSpy.Core.Scripting.Syntax;

public sealed record LiteralExpression(TextSpan Span, LiteralKind Kind, object? Value, string Suffix) : Expression(Span);
