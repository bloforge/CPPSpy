namespace CppSpy.Core.Scripting.Syntax;

public sealed record AssignmentExpression(TextSpan Span, string Operator, Expression Target, Expression Value) : Expression(Span);
