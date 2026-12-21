namespace CppSpy.Core.Scripting.Syntax;

public sealed record IsExpression(TextSpan Span, Expression Operand, TypeSyntax Type, string? Designation = null) : Expression(Span);
