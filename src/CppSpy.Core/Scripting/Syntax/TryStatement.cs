namespace CppSpy.Core.Scripting.Syntax;

public sealed record TryStatement(TextSpan Span, Block Body, IReadOnlyList<CatchClause> Catches, Block? FinallyBlock) : Statement(Span);
