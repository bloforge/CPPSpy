namespace CppSpy.Core.Scripting.Syntax;

public sealed record MemberAccessExpression(TextSpan Span, Expression Target, string Name, IReadOnlyList<TypeSyntax> TypeArguments) : Expression(Span);
