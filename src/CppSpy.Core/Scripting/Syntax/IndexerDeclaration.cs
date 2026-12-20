namespace CppSpy.Core.Scripting.Syntax;

public sealed record IndexerDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    TypeSyntax Type,
    IReadOnlyList<Parameter> Parameters,
    IReadOnlyList<Accessor> Accessors) : MemberDeclaration(Span, Modifiers);
