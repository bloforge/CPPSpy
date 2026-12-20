namespace CppSpy.Core.Scripting.Syntax;

public sealed record WhileStatement(TextSpan Span, Expression Condition, Statement Body) : Statement(Span);
