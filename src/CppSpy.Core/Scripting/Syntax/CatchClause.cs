namespace CppSpy.Core.Scripting.Syntax;

public sealed record CatchClause(TextSpan Span, TypeSyntax? Type, string? Name, Block Body) : SyntaxNode(Span);
