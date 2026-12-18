namespace CppSpy.Core.Analysis;

public static class NameRank
{
    private const int TierWeight = 100_000;

    public static int? Score(string candidate, string query)
    {
        if (query.Length == 0 || candidate.Length == 0) return null;
        int tier = Tier(candidate.AsSpan(), query.AsSpan());
        return tier < 0 ? null : tier * TierWeight + Math.Min(candidate.Length, TierWeight - 1);
    }

    private static int Tier(ReadOnlySpan<char> candidate, ReadOnlySpan<char> query)
    {
        var name = Name(candidate);
        if (name.Equals(query, StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 1;
        if (StartsWord(name, query)) return 2;
        if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) return 3;
        if (WordInitials(name, query)) return 4;
        return IsSubsequence(name, query) ? 5 : -1;
    }

    private static ReadOnlySpan<char> Name(ReadOnlySpan<char> candidate)
    {
        int paren = candidate.IndexOf('(');
        var head = paren >= 0 ? candidate[..paren] : candidate;
        int dot = head.LastIndexOf('.');
        return dot >= 0 ? head[(dot + 1)..] : head;
    }

    private static bool StartsWord(ReadOnlySpan<char> name, ReadOnlySpan<char> query)
    {
        int offset = 0;
        while (offset < name.Length)
        {
            int at = name[offset..].IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            if (IsWordStart(name, offset + at)) return true;
            offset += at + 1;
        }
        return false;
    }

    private static bool WordInitials(ReadOnlySpan<char> name, ReadOnlySpan<char> query)
    {
        int matched = 0;
        for (int i = 0; i < name.Length && matched < query.Length; i++)
            if (IsWordStart(name, i) && SameChar(name[i], query[matched])) matched++;
        return matched == query.Length;
    }

    private static bool IsSubsequence(ReadOnlySpan<char> name, ReadOnlySpan<char> query)
    {
        int matched = 0;
        for (int i = 0; i < name.Length && matched < query.Length; i++)
            if (SameChar(name[i], query[matched])) matched++;
        return matched == query.Length;
    }

    private static bool IsWordStart(ReadOnlySpan<char> name, int at)
    {
        if (at == 0) return true;
        char before = name[at - 1];
        if (!char.IsLetterOrDigit(before)) return true;
        return char.IsUpper(name[at]) && char.IsLower(before);
    }

    private static bool SameChar(char left, char right) => char.ToUpperInvariant(left) == char.ToUpperInvariant(right);
}
