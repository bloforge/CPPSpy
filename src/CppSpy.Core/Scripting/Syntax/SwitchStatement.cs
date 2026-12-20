namespace CppSpy.Core.Scripting.Syntax;

public sealed record SwitchStatement(TextSpan Span, Expression Governing, IReadOnlyList<SwitchSection> Sections) : Statement(Span);
