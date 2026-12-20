namespace CppSpy.Core.Scripting.Syntax;

public sealed record DoWhileStatement(TextSpan Span, Statement Body, Expression Condition) : Statement(Span);
