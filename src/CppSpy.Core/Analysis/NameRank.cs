namespace CppSpy.Core.Analysis;

public static class NameRank
{
    private const int TierWeight = 100_000;

    public static int? Score(string candidate, string query)
    {
        if (query.Length == 0 || candidate.Length == 0) return null;
        if (candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) return null;
        return Tier(candidate, query) * TierWeight + Math.Min(candidate.Length, TierWeight - 1);
    }

    private static int Tier(string candidate, string query)
    {
        string name = Name(candidate);
        if (name.Equals(query, StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 1;
        return StartsWord(candidate, query) ? 2 : 3;
    }

    private static string Name(string candidate)
    {
        int paren = candidate.IndexOf('(');
        string head = paren >= 0 ? candidate[..paren] : candidate;
        int dot = head.LastIndexOf('.');
        return dot >= 0 ? head[(dot + 1)..] : head;
    }

    private static bool StartsWord(string candidate, string query)
    {
        for (int at = candidate.IndexOf(query, StringComparison.OrdinalIgnoreCase); at >= 0;)
        {
            if (IsWordStart(candidate, at)) return true;
            if (at + 1 >= candidate.Length) break;
            at = candidate.IndexOf(query, at + 1, StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private static bool IsWordStart(string candidate, int at)
    {
        if (at == 0) return true;
        char before = candidate[at - 1];
        if (!char.IsLetterOrDigit(before)) return true;
        return char.IsUpper(candidate[at]) && char.IsLower(before);
    }
}
