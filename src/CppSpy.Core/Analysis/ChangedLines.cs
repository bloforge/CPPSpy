namespace CppSpy.Core.Analysis;

public static class ChangedLines
{
    public static HashSet<int> Of(string before, string after)
    {
        var changed = new HashSet<int>();
        int line = 0;
        foreach (var row in LineDiff.Compare(before, after))
        {
            if (row.NewLine is { } number) line = number;
            if (row.Change != "same") changed.Add(Math.Max(1, line));
        }
        return changed;
    }
}
