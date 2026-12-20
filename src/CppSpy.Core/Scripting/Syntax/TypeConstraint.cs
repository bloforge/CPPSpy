namespace CppSpy.Core.Scripting.Syntax;

public sealed record TypeConstraint(TextSpan Span, string TypeParameter, ConstraintKind Kind, TypeSyntax? Type) : SyntaxNode(Span);
