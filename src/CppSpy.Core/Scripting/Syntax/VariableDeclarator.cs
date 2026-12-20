namespace CppSpy.Core.Scripting.Syntax;

public sealed record VariableDeclarator(TextSpan Span, string Name, Expression? Initializer) : SyntaxNode(Span);
