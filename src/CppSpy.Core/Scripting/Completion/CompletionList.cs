namespace CppSpy.Core.Scripting.Completion;

public sealed record CompletionList(int Start, int Length, IReadOnlyList<CompletionItem> Items)
{
    public static CompletionList Empty(int offset) => new(offset, 0, Array.Empty<CompletionItem>());

    public IReadOnlyList<CompletionItem> Matching(string prefix) =>
        Items.Where(item => item.Text.Contains(prefix, StringComparison.OrdinalIgnoreCase) || WordStarts(item.Text, prefix))
            .OrderByDescending(item => Rank(item.Text, prefix))
            .ThenBy(item => item.Text, StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal static bool WordStarts(string text, string prefix) => prefix.Length > 0 && WordStarts(text, 0, prefix, 0);

    private static bool WordStarts(string text, int at, string prefix, int matched)
    {
        if (matched == prefix.Length) return true;
        for (int i = at; i < text.Length; i++)
        {
            if (i > at && !IsWordStart(text, i)) continue;
            if (SameLetter(text[i], prefix[matched]) && WordStarts(text, i + 1, prefix, matched + 1)) return true;
            if (matched == 0) return false;
        }
        return false;
    }

    private static bool IsWordStart(string text, int index)
    {
        if (index == 0) return true;
        char previous = text[index - 1], current = text[index];
        if (previous == '_') return current != '_';
        if (char.IsUpper(current)) return !char.IsUpper(previous) || (index + 1 < text.Length && char.IsLower(text[index + 1]));
        return char.IsDigit(current) && !char.IsDigit(previous);
    }

    private static bool SameLetter(char left, char right) => char.ToUpperInvariant(left) == char.ToUpperInvariant(right);

    private static int Rank(string text, string prefix)
    {
        if (text == prefix) return 4;
        if (text.StartsWith(prefix, StringComparison.Ordinal)) return 3;
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return 2;
        return WordStarts(text, prefix) ? 1 : 0;
    }
}
