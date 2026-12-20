namespace CppSpy.Core.Scripting.Syntax;

public sealed record CompilationUnit(
    TextSpan Span,
    IReadOnlyList<UsingDirective> Usings,
    IReadOnlyList<NamespaceDeclaration> Namespaces,
    IReadOnlyList<TypeDeclaration> Types) : SyntaxNode(Span);
