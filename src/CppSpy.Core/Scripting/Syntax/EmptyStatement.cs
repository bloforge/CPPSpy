namespace CppSpy.Core.Scripting.Syntax;

public sealed record EmptyStatement(TextSpan Span) : Statement(Span);
