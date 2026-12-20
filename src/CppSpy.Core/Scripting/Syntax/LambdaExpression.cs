namespace CppSpy.Core.Scripting.Syntax;

public sealed record LambdaExpression(TextSpan Span, IReadOnlyList<Parameter> Parameters, SyntaxNode Body) : Expression(Span);
