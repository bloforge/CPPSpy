namespace CppSpy.Core.Scripting.Syntax;

public sealed record LocalDeclaration(TextSpan Span, bool IsConst, TypeSyntax? Type, IReadOnlyList<VariableDeclarator> Variables) : Statement(Span);
