namespace CppSpy.Core.Scripting.Syntax;

public sealed record IfStatement(TextSpan Span, Expression Condition, Statement ThenStatement, Statement? ElseStatement) : Statement(Span);
