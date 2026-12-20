namespace CppSpy.Core.Scripting.Syntax;

public sealed record EventDeclaration(TextSpan Span, IReadOnlyList<string> Modifiers, TypeSyntax Type, string Name) : MemberDeclaration(Span, Modifiers);
