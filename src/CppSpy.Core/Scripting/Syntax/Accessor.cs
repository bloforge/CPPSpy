namespace CppSpy.Core.Scripting.Syntax;

public sealed record Accessor(TextSpan Span, string Kind, IReadOnlyList<string> Modifiers, Block? Body) : SyntaxNode(Span);
