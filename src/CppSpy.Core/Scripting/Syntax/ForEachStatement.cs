namespace CppSpy.Core.Scripting.Syntax;

public sealed record ForEachStatement(TextSpan Span, TypeSyntax? Type, string Name, Expression Collection, Statement Body) : Statement(Span);
