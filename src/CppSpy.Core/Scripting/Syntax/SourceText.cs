namespace CppSpy.Core.Scripting.Syntax;

public sealed class SourceText
{
    private readonly int[] _lineStarts;

    public SourceText(string text)
    {
        Text = text;
        _lineStarts = LineStartsOf(text);
    }

    public string Text { get; }

    public int LineCount => _lineStarts.Length;

    public (int Line, int Column) LineColumn(int offset)
    {
        int clamped = Math.Clamp(offset, 0, Text.Length);
        int index = Array.BinarySearch(_lineStarts, clamped);
        if (index < 0) index = ~index - 1;
        return (index + 1, clamped - _lineStarts[index] + 1);
    }

    private static int[] LineStartsOf(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') starts.Add(i + 1);
            else if (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')) starts.Add(i + 1);
        }
        return starts.ToArray();
    }
}
