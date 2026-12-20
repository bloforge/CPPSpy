namespace CppSpy.Core.Scripting.Syntax;

public sealed record ReturnStatement(TextSpan Span, Expression? Value) : Statement(Span);
