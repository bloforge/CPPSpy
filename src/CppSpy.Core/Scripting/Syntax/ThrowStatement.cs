namespace CppSpy.Core.Scripting.Syntax;

public sealed record ThrowStatement(TextSpan Span, Expression? Value) : Statement(Span);
