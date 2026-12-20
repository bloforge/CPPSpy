namespace CppSpy.Core.Scripting.Syntax;

public abstract record MemberDeclaration(TextSpan Span, IReadOnlyList<string> Modifiers) : SyntaxNode(Span)
{
    public IReadOnlyList<string> Attributes { get; init; } = [];
}
