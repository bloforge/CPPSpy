namespace CppSpy.Core.Scripting.Syntax;

public sealed record UsingDirective(TextSpan Span, string Name, string? Alias, bool IsStatic) : SyntaxNode(Span);
