namespace CppSpy.Core.Scripting.Syntax;

public abstract record TypeDeclaration(TextSpan Span, IReadOnlyList<string> Modifiers, string Name) : MemberDeclaration(Span, Modifiers);
