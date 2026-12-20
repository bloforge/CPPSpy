namespace CppSpy.Core.Scripting.Syntax;

public abstract record Statement(TextSpan Span) : SyntaxNode(Span);
