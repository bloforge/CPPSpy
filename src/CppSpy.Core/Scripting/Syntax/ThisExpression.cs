namespace CppSpy.Core.Scripting.Syntax;

public sealed record ThisExpression(TextSpan Span) : Expression(Span);
