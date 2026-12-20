namespace CppSpy.Core.Scripting.Syntax;

public sealed record DelegateDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    string Name,
    TypeSyntax ReturnType,
    IReadOnlyList<Parameter> Parameters) : TypeDeclaration(Span, Modifiers, Name);
