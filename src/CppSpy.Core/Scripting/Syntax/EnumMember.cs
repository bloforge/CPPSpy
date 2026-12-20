namespace CppSpy.Core.Scripting.Syntax;

public sealed record EnumMember(TextSpan Span, string Name, Expression? Value) : SyntaxNode(Span);
