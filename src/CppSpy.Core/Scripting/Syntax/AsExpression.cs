namespace CppSpy.Core.Scripting.Syntax;

public sealed record AsExpression(TextSpan Span, Expression Operand, TypeSyntax Type) : Expression(Span);
