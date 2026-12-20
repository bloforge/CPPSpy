namespace CppSpy.Core.Scripting.Syntax;

public sealed record NamespaceDeclaration(
    TextSpan Span,
    string Name,
    IReadOnlyList<UsingDirective> Usings,
    IReadOnlyList<NamespaceDeclaration> Namespaces,
    IReadOnlyList<TypeDeclaration> Types) : SyntaxNode(Span);
