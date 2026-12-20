namespace CppSpy.Core.Scripting.Syntax;

public sealed record InvocationExpression(TextSpan Span, Expression Callee, IReadOnlyList<Argument> Arguments) : Expression(Span);
