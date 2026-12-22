namespace CppSpy.Core.Scripting.Fixes;

internal static class NameDistance
{
    private const int MinPrefix = 3;

    public static int? Score(string typed, string name)
    {
        if (typed == name) return null;
        if (string.Equals(typed, name, StringComparison.OrdinalIgnoreCase)) return 0;
        int allowed = Math.Max(1, typed.Length / 3);
        if (Math.Abs(typed.Length - name.Length) <= allowed && Edits(typed.ToLowerInvariant(), name.ToLowerInvariant()) is var edits && edits <= allowed) return edits * 10;
        return typed.Length >= MinPrefix && name.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? 40 + Math.Min(name.Length - typed.Length, 40) : null;
    }

    public static int Edits(string a, string b)
    {
        var table = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) table[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) table[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                table[i, j] = Math.Min(Math.Min(table[i - 1, j] + 1, table[i, j - 1] + 1), table[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) table[i, j] = Math.Min(table[i, j], table[i - 2, j - 2] + 1);
            }
        return table[a.Length, b.Length];
    }
}
