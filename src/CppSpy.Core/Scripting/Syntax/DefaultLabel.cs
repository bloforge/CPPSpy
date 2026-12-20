namespace CppSpy.Core.Scripting.Syntax;

public sealed record DefaultLabel(TextSpan Span) : SwitchLabel(Span);
