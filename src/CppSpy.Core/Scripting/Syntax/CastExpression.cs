namespace CppSpy.Core.Scripting.Syntax;

public sealed record CastExpression(TextSpan Span, TypeSyntax Type, Expression Operand) : Expression(Span);
