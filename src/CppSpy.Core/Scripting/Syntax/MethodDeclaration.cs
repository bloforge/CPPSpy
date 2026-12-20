namespace CppSpy.Core.Scripting.Syntax;

public sealed record MethodDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    TypeSyntax ReturnType,
    string Name,
    IReadOnlyList<TypeParameter> TypeParameters,
    IReadOnlyList<Parameter> Parameters,
    IReadOnlyList<TypeConstraint> Constraints,
    Block? Body) : MemberDeclaration(Span, Modifiers);
