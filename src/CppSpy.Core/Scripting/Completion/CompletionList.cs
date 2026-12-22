namespace CppSpy.Core.Scripting.Completion;

public sealed record CompletionList(int Start, int Length, IReadOnlyList<CompletionItem> Items)
{
    public static CompletionList Empty(int offset) => new(offset, 0, Array.Empty<CompletionItem>());

    public IReadOnlyList<CompletionItem> Matching(string prefix) =>
        Items.Where(item => item.Text.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => Rank(item.Text, prefix))
            .ThenBy(item => item.Text, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static int Rank(string text, string prefix)
    {
        if (text == prefix) return 3;
        if (text.StartsWith(prefix, StringComparison.Ordinal)) return 2;
        return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }
}
