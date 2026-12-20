namespace CppSpy.Core.Scripting.Syntax;

public sealed record TypeOfExpression(TextSpan Span, TypeSyntax Type) : Expression(Span);
