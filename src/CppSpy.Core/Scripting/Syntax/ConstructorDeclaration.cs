namespace CppSpy.Core.Scripting.Syntax;

public sealed record ConstructorDeclaration(
    TextSpan Span,
    IReadOnlyList<string> Modifiers,
    string Name,
    IReadOnlyList<Parameter> Parameters,
    ConstructorInitializer? Initializer,
    Block? Body) : MemberDeclaration(Span, Modifiers);
