namespace CppSpy.Core.Scripting.Syntax;

public sealed record Block(TextSpan Span, IReadOnlyList<Statement> Statements) : Statement(Span);
