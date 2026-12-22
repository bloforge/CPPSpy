namespace CppSpy.Core.Scripting.Syntax;

public static class LineComments
{
    private const string Mark = "//";

    public static IReadOnlyList<string> Toggle(IReadOnlyList<string> lines)
    {
        var written = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        if (written.Count == 0) return lines;
        if (written.All(line => line.TrimStart().StartsWith(Mark, StringComparison.Ordinal))) return lines.Select(Uncomment).ToList();
        int column = written.Min(line => line.Length - line.TrimStart().Length);
        return lines.Select(line => string.IsNullOrWhiteSpace(line) ? line : line.Insert(column, Mark + " ")).ToList();
    }

    private static string Uncomment(string line)
    {
        int at = line.IndexOf(Mark, StringComparison.Ordinal);
        if (at < 0) return line;
        int length = at + Mark.Length < line.Length && line[at + Mark.Length] == ' ' ? Mark.Length + 1 : Mark.Length;
        return line.Remove(at, length);
    }
}
