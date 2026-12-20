namespace CppSpy.Core.Scripting.Syntax;

public sealed record ArrayCreationExpression(TextSpan Span, TypeSyntax? ElementType, IReadOnlyList<Expression> Lengths, int Rank, InitializerExpression? Initializer) : Expression(Span);
