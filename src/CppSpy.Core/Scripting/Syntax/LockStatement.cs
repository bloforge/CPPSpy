namespace CppSpy.Core.Scripting.Syntax;

public sealed record LockStatement(TextSpan Span, Expression Target, Statement Body) : Statement(Span);
