namespace CppSpy.Core.Scripting.Syntax;

public sealed record BreakStatement(TextSpan Span) : Statement(Span);
