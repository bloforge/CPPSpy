namespace CppSpy.Core.Il2Cpp;

internal static class CodeTextMatch
{
    internal static List<(int Line, string Text)> Lines(string text, string query)
    {
        var hits = new List<(int Line, string Text)>();
        if (query.Length == 0) return hits;
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
            if (trimmed.Contains(query, StringComparison.OrdinalIgnoreCase)) hits.Add((i + 1, trimmed));
        }
        return hits;
    }
}
