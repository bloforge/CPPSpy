namespace CppSpy.Core.Scripting.Syntax;

public sealed record PredefinedType(TextSpan Span, string Keyword) : TypeSyntax(Span);
