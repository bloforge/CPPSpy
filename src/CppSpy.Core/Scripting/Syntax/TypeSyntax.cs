namespace CppSpy.Core.Scripting.Syntax;

public abstract record TypeSyntax(TextSpan Span) : SyntaxNode(Span);
