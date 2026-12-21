namespace CppSpy.Core.Scripting.Syntax;

public sealed record UsingStatement(TextSpan Span, LocalDeclaration? Declaration, Expression? Resource, Statement Body) : Statement(Span);
