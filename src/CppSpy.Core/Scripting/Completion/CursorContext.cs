using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Completion;

internal sealed record CursorContext(int Start, string Prefix, bool AfterDot, bool AfterNew)
{
    public static CursorContext? At(string text, int offset)
    {
        var tokens = TokensBefore(text, offset, out bool inside);
        if (inside) return null;
        var last = tokens.Count > 0 ? tokens[^1] : default;
        bool typing = tokens.Count > 0 && last.End == offset && last.Kind is TokenKind.Identifier or TokenKind.Keyword;
        if (!typing && InComment(text[(tokens.Count > 0 ? last.End : 0)..offset])) return null;
        if (!typing && tokens.Count > 0 && last.End == offset && last.Kind is TokenKind.Integer or TokenKind.Real) return null;
        int before = tokens.Count - (typing ? 2 : 1);
        bool afterDot = before >= 0 && IsPunctuator(tokens[before], ".");
        if (afterDot && before > 0 && tokens[before - 1].Kind is TokenKind.Integer or TokenKind.Real) return null;
        bool afterNew = before >= 0 && tokens[before] is { Kind: TokenKind.Keyword, Text: "new" };
        return typing
            ? new CursorContext(last.Start, text[last.Start..offset], afterDot, afterNew)
            : new CursorContext(offset, "", afterDot, afterNew);
    }

    public static (int NameStart, int Open, int Argument)? CallAt(string text, int offset)
    {
        var tokens = TokensBefore(text, offset, out _);
        int depth = 0, argument = 0;
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            if (IsPunctuator(token, ")") || IsPunctuator(token, "]") || IsPunctuator(token, "}")) depth++;
            else if (IsPunctuator(token, "[") || IsPunctuator(token, "{") || IsPunctuator(token, "("))
            {
                if (depth > 0) { depth--; continue; }
                if (token.Text != "(" || i == 0 || tokens[i - 1].Kind != TokenKind.Identifier) return null;
                return (tokens[i - 1].Start, token.Start, argument);
            }
            else if (depth == 0 && IsPunctuator(token, ";")) return null;
            else if (depth == 0 && IsPunctuator(token, ",")) argument++;
        }
        return null;
    }

    private static List<Token> TokensBefore(string text, int offset, out bool inside)
    {
        var tokens = new List<Token>();
        var lexer = new Lexer(text, 0, text.Length, new List<Diagnostic>());
        inside = false;
        for (var token = lexer.Next(); token.Kind != TokenKind.EndOfFile && token.Start < offset; token = lexer.Next())
        {
            if (token.End <= offset)
            {
                tokens.Add(token);
                continue;
            }
            inside = token.Kind is TokenKind.String or TokenKind.InterpolatedString or TokenKind.Character or TokenKind.Integer or TokenKind.Real or TokenKind.Unknown;
            if (!inside) tokens.Add(token with { End = offset });
            break;
        }
        return tokens;
    }

    private static bool IsPunctuator(Token token, string text) => token.Kind == TokenKind.Punctuator && token.Text == text;

    private static bool InComment(string gap)
    {
        string line = gap[(gap.LastIndexOf('\n') + 1)..];
        return line.Contains("//", StringComparison.Ordinal) || gap.LastIndexOf("/*", StringComparison.Ordinal) > gap.LastIndexOf("*/", StringComparison.Ordinal);
    }
}
