namespace CppSpy.Core.Scripting.Syntax;

public sealed record SwitchSection(TextSpan Span, IReadOnlyList<SwitchLabel> Labels, IReadOnlyList<Statement> Statements) : SyntaxNode(Span);
