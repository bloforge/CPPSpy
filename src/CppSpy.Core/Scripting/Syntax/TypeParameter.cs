namespace CppSpy.Core.Scripting.Syntax;

public sealed record TypeParameter(TextSpan Span, string Name) : SyntaxNode(Span);
