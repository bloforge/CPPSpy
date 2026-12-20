namespace CppSpy.Core.Scripting.Syntax;

public sealed record LabeledStatement(TextSpan Span, string Label, Statement Statement) : Statement(Span);
