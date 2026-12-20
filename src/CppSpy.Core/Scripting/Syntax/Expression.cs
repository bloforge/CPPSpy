namespace CppSpy.Core.Scripting.Syntax;

public abstract record Expression(TextSpan Span) : SyntaxNode(Span);
