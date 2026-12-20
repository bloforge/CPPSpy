namespace CppSpy.Core.Scripting.Syntax;

public sealed record FieldDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    TypeSyntax Type,
    IReadOnlyList<VariableDeclarator> Variables) : MemberDeclaration(Span, Modifiers);
