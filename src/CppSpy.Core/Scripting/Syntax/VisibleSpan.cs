namespace CppSpy.Core.Scripting.Syntax;

public static class VisibleSpan
{
    public static TextSpan? Of(string text, TextSpan span)
    {
        if (span is { Start: 0, Length: 0 } || span.Start < 0 || span.Start > text.Length) return null;
        int start = span.Start, end = Math.Min(span.End, text.Length);
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        int newLine = text.AsSpan(start, end - start).IndexOfAny('\r', '\n');
        if (newLine >= 0) end = start + newLine;
        if (end > start) return new TextSpan(start, end - start);
        while (end < text.Length && IsWord(text[end])) end++;
        if (end > start) return new TextSpan(start, end - start);
        while (start > 0 && char.IsWhiteSpace(text[start - 1])) start--;
        return start > 0 ? new TextSpan(start - 1, 1) : null;
    }

    private static bool IsWord(char character) => char.IsLetterOrDigit(character) || character == '_';
}
