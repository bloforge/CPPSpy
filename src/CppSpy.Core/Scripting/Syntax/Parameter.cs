namespace CppSpy.Core.Scripting.Syntax;

public sealed record Parameter(TextSpan Span, RefKind RefKind, bool IsParams, TypeSyntax? Type, string Name, Expression? DefaultValue) : SyntaxNode(Span)
{
    public IReadOnlyList<string> Attributes { get; init; } = [];
}
