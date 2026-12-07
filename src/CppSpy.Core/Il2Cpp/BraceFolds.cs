namespace CppSpy.Core.Il2Cpp;

public static class BraceFolds
{
    public static List<(int Start, int End)> Find(string text)
    {
        var folds = new List<(int Start, int End)>();
        var stack = new Stack<int>();
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character == '"') { i = SkipString(text, i); continue; }
            if (character == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
            if (character == '{') stack.Push(i);
            else if (character == '}' && stack.Count > 0)
            {
                int start = stack.Pop();
                if (text.AsSpan(start, i - start).Contains('\n')) folds.Add((start, i + 1));
            }
        }
        folds.Sort((a, b) => a.Start.CompareTo(b.Start));
        return folds;
    }

    private static int SkipString(string text, int i)
    {
        for (i++; i < text.Length && text[i] != '\n'; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i;
        }
        return i;
    }
}
