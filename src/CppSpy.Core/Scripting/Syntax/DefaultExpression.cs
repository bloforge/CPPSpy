namespace CppSpy.Core.Scripting.Syntax;

public sealed record DefaultExpression(TextSpan Span, TypeSyntax? Type) : Expression(Span);
