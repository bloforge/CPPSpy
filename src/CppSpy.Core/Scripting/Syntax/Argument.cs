namespace CppSpy.Core.Scripting.Syntax;

public sealed record Argument(TextSpan Span, RefKind RefKind, string? Name, Expression Value) : SyntaxNode(Span);
