namespace CppSpy.Core.Il2Cpp;

public static class CodeLine
{
    public static Result<int> Parse(string text, int lineCount)
    {
        string trimmed = text.Trim();
        if (trimmed.Length is 0 or > 9 || !trimmed.All(char.IsAsciiDigit)) return Result<int>.Fail("enter a line number");
        int line = int.Parse(trimmed);
        if (line < 1 || line > lineCount) return Result<int>.Fail($"enter a line from 1 to {lineCount}");
        return Result<int>.Ok(line);
    }
}
