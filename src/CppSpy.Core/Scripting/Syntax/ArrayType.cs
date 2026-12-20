namespace CppSpy.Core.Scripting.Syntax;

public sealed record ArrayType(TextSpan Span, TypeSyntax ElementType, int Rank) : TypeSyntax(Span);
