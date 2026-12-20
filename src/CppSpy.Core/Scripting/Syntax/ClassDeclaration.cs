namespace CppSpy.Core.Scripting.Syntax;

public sealed record ClassDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    string Name,
    ClassKind Kind,
    IReadOnlyList<TypeParameter> TypeParameters,
    IReadOnlyList<TypeSyntax> BaseTypes,
    IReadOnlyList<TypeConstraint> Constraints,
    IReadOnlyList<MemberDeclaration> Members) : TypeDeclaration(Span, Modifiers, Name);
