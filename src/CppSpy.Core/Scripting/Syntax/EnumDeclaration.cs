namespace CppSpy.Core.Scripting.Syntax;

public sealed record EnumDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    string Name,
    TypeSyntax? UnderlyingType,
    IReadOnlyList<EnumMember> Members) : TypeDeclaration(Span, Modifiers, Name);
