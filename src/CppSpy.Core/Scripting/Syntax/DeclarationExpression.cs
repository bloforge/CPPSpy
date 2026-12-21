namespace CppSpy.Core.Scripting.Syntax;

public sealed record DeclarationExpression(TextSpan Span, TypeSyntax? Type, string Name) : Expression(Span);
