namespace CppSpy.Core.Scripting.Syntax;

public sealed record ObjectCreationExpression(TextSpan Span, TypeSyntax? Type, IReadOnlyList<Argument> Arguments, InitializerExpression? Initializer) : Expression(Span);
