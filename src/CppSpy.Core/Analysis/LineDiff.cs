namespace CppSpy.Core.Analysis;

public static class LineDiff
{
    private const int MaxEdits = 2000;

    public static List<LineDiffRow> Compare(string oldText, string newText)
    {
        var olds = Split(oldText);
        var news = Split(newText);
        int start = 0;
        while (start < olds.Length && start < news.Length && olds[start] == news[start]) start++;
        int oldEnd = olds.Length, newEnd = news.Length;
        while (oldEnd > start && newEnd > start && olds[oldEnd - 1] == news[newEnd - 1]) { oldEnd--; newEnd--; }

        var rows = new List<LineDiffRow>();
        for (int i = 0; i < start; i++) rows.Add(Same(olds, news, i, i));
        int oldAt = start, newAt = start;
        foreach (var (oldLine, newLine) in Common(olds, news, start, oldEnd, newEnd))
        {
            AddChanged(rows, olds, news, oldAt, oldLine, newAt, newLine);
            rows.Add(Same(olds, news, oldLine, newLine));
            (oldAt, newAt) = (oldLine + 1, newLine + 1);
        }
        AddChanged(rows, olds, news, oldAt, oldEnd, newAt, newEnd);
        for (int i = 0; oldEnd + i < olds.Length; i++) rows.Add(Same(olds, news, oldEnd + i, newEnd + i));
        return rows;
    }

    private static string[] Split(string text)
    {
        if (text.Length == 0) return Array.Empty<string>();
        string lines = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return (lines.EndsWith('\n') ? lines[..^1] : lines).Split('\n');
    }

    private static LineDiffRow Same(string[] olds, string[] news, int oldLine, int newLine) =>
        new("same", oldLine + 1, olds[oldLine], newLine + 1, news[newLine]);

    private static void AddChanged(List<LineDiffRow> rows, string[] olds, string[] news, int oldStart, int oldEnd, int newStart, int newEnd)
    {
        int oldCount = oldEnd - oldStart, newCount = newEnd - newStart;
        for (int i = 0; i < Math.Max(oldCount, newCount); i++)
        {
            bool hasOld = i < oldCount, hasNew = i < newCount;
            rows.Add(new LineDiffRow(hasOld && hasNew ? "changed" : hasOld ? "removed" : "added",
                hasOld ? oldStart + i + 1 : null, hasOld ? olds[oldStart + i] : "",
                hasNew ? newStart + i + 1 : null, hasNew ? news[newStart + i] : ""));
        }
    }

    private static List<(int Old, int New)> Common(string[] olds, string[] news, int start, int oldEnd, int newEnd)
    {
        int oldCount = oldEnd - start, newCount = newEnd - start;
        if (oldCount == 0 || newCount == 0) return new();

        int limit = Math.Min(oldCount + newCount, MaxEdits);
        var reach = new int[2 * limit + 3];
        int middle = limit + 1;
        var history = new List<int[]>();
        for (int edits = 0; edits <= limit; edits++)
        {
            history.Add(reach[(middle - edits - 1)..(middle + edits + 2)]);
            for (int diagonal = -edits; diagonal <= edits; diagonal += 2)
            {
                bool down = diagonal == -edits || (diagonal != edits && reach[middle + diagonal - 1] < reach[middle + diagonal + 1]);
                int x = down ? reach[middle + diagonal + 1] : reach[middle + diagonal - 1] + 1;
                int y = x - diagonal;
                while (x < oldCount && y < newCount && olds[start + x] == news[start + y]) { x++; y++; }
                reach[middle + diagonal] = x;
                if (x >= oldCount && y >= newCount) return Trace(history, start, oldCount, newCount);
            }
        }
        return new();
    }

    private static List<(int Old, int New)> Trace(List<int[]> history, int start, int x, int y)
    {
        var pairs = new List<(int Old, int New)>();
        for (int edits = history.Count - 1; edits >= 0; edits--)
        {
            var reach = history[edits];
            int middle = edits + 1, diagonal = x - y;
            bool down = diagonal == -edits || (diagonal != edits && reach[middle + diagonal - 1] < reach[middle + diagonal + 1]);
            int previousDiagonal = down ? diagonal + 1 : diagonal - 1;
            int previousX = edits == 0 ? 0 : reach[middle + previousDiagonal];
            int previousY = edits == 0 ? 0 : previousX - previousDiagonal;
            while (x > previousX && y > previousY) pairs.Add((start + --x, start + --y));
            (x, y) = (previousX, previousY);
        }
        pairs.Reverse();
        return pairs;
    }
}
