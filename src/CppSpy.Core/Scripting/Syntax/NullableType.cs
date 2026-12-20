namespace CppSpy.Core.Scripting.Syntax;

public sealed record NullableType(TextSpan Span, TypeSyntax ElementType) : TypeSyntax(Span);
