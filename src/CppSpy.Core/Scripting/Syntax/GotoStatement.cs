namespace CppSpy.Core.Scripting.Syntax;

public sealed record GotoStatement(TextSpan Span, string Label) : Statement(Span);
