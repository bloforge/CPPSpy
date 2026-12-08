namespace CppSpy.Core.Il2Cpp;

public static class CodeClipboard
{
    public static string Markdown(string code, string syntax)
    {
        string body = code.TrimEnd('\r', '\n');
        string fence = new('`', Math.Max(3, LongestBacktickRun(body) + 1));
        return $"{fence}{Language(syntax)}\n{body}\n{fence}\n";
    }

    private static string Language(string syntax) => syntax switch
    {
        "C#" => "csharp",
        "C++" => "cpp",
        _ => "",
    };

    private static int LongestBacktickRun(string text)
    {
        int longest = 0, run = 0;
        foreach (char character in text)
        {
            run = character == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }
}
