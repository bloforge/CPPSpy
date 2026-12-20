namespace CppSpy.Core.Scripting.Syntax;

public sealed record ForStatement(
    TextSpan Span,
    IReadOnlyList<Statement> Initializers,
    Expression? Condition,
    IReadOnlyList<Expression> Iterators,
    Statement Body) : Statement(Span);
