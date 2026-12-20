namespace CppSpy.Core.Scripting.Syntax;

public sealed record CaseLabel(TextSpan Span, Expression Value) : SwitchLabel(Span);
