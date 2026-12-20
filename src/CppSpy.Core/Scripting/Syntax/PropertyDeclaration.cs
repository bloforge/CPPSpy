namespace CppSpy.Core.Scripting.Syntax;

public sealed record PropertyDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    TypeSyntax Type,
    string Name,
    IReadOnlyList<Accessor> Accessors) : MemberDeclaration(Span, Modifiers);
