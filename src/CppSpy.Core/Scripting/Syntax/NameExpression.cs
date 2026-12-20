namespace CppSpy.Core.Scripting.Syntax;

public sealed record NameExpression(TextSpan Span, string Name, IReadOnlyList<TypeSyntax> TypeArguments) : Expression(Span);
