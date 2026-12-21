namespace CppSpy.Core.Scripting.Syntax;

public sealed record PointerType(TextSpan Span, TypeSyntax ElementType) : TypeSyntax(Span);
