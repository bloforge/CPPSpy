namespace CppSpy.Core.Scripting.Syntax;

public sealed record ConstructorInitializer(TextSpan Span, bool IsBase, IReadOnlyList<Argument> Arguments) : SyntaxNode(Span);
