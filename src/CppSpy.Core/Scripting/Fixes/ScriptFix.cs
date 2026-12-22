using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

public sealed record ScriptFix(string Title, TextSpan Span, string Text, bool IsSure = false)
{
    internal bool CanReveal { get; init; }

    internal bool IsClose { get; init; }

    public string ApplyTo(string text) => string.Concat(text.AsSpan(0, Span.Start), Text, text.AsSpan(Span.End));
}
