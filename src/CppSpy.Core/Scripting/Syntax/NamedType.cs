namespace CppSpy.Core.Scripting.Syntax;

public sealed record NamedType(TextSpan Span, TypeSyntax? Qualifier, string Name, IReadOnlyList<TypeSyntax> TypeArguments) : TypeSyntax(Span);
