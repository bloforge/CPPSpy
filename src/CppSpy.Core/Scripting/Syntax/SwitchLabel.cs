namespace CppSpy.Core.Scripting.Syntax;

public abstract record SwitchLabel(TextSpan Span) : SyntaxNode(Span);
