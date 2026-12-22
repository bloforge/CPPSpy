using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

internal sealed class FixContext
{
    private readonly List<Token> _tokens = new();

    public FixContext(ScriptSymbols symbols, string text, Diagnostic error)
    {
        Symbols = symbols;
        Text = text;
        Error = error;
        var lexer = new Lexer(text, 0, text.Length, new List<Diagnostic>());
        for (var token = lexer.Next(); token.Kind != TokenKind.EndOfFile; token = lexer.Next()) _tokens.Add(token);
    }

    public ScriptSymbols Symbols { get; }

    public string Text { get; }

    public Diagnostic Error { get; }

    public TextSpan Span => Error.Span;

    public string Marked => Slice(Span);

    public string NewLine => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    public string Slice(TextSpan span) => Text[Math.Min(span.Start, Text.Length)..Math.Min(span.End, Text.Length)];

    public Token? TokenAt(int offset) => IndexAt(offset) is var index && index >= 0 ? _tokens[index] : null;

    public Token? TokenBefore(int offset) => _tokens.LastOrDefault(token => token.End <= offset) is { Text: not null } token ? token : null;

    public Token? TokenAfter(int offset) => _tokens.FirstOrDefault(token => token.Start >= offset) is { Text: not null } token ? token : null;

    public Token? LastName(TextSpan span) => _tokens.LastOrDefault(token => token.Kind == TokenKind.Identifier && token.Start >= span.Start && token.End <= span.End) is { Text: not null } token ? token : null;

    public Token? FirstName(TextSpan span) => _tokens.FirstOrDefault(token => token.Kind == TokenKind.Identifier && token.Start >= span.Start && token.End <= span.End) is { Text: not null } token ? token : null;

    public bool StartsStatement(int offset) => TokenBefore(offset) is not { } before || IsMark(before, ";") || IsMark(before, "{") || IsMark(before, "}");

    public Token? StatementStart(int offset)
    {
        int index = _tokens.FindLastIndex(token => token.End <= offset);
        while (index > 0 && !IsMark(_tokens[index - 1], ";") && !IsMark(_tokens[index - 1], "{") && !IsMark(_tokens[index - 1], "}")) index--;
        return index >= 0 ? _tokens[index] : null;
    }

    public TextSpan? StatementAt(int offset)
    {
        int index = IndexAt(offset);
        if (index < 0) return null;
        int first = index, last = index;
        while (first > 0 && !IsMark(_tokens[first - 1], ";") && !IsMark(_tokens[first - 1], "{") && !IsMark(_tokens[first - 1], "}")) first--;
        while (last < _tokens.Count && !IsMark(_tokens[last], ";"))
        {
            if (IsMark(_tokens[last], "{") || IsMark(_tokens[last], "}")) return null;
            last++;
        }
        return last < _tokens.Count ? new TextSpan(_tokens[first].Start, _tokens[last].End - _tokens[first].Start) : null;
    }

    public List<TextSpan>? ArgumentsAfter(int offset, out int close)
    {
        close = -1;
        int index = _tokens.FindIndex(token => token.Start >= offset && IsMark(token, "("));
        if (index < 0) return null;
        var arguments = new List<TextSpan>();
        int depth = 0, start = _tokens[index].End;
        for (int i = index; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            if (IsMark(token, "(") || IsMark(token, "[") || IsMark(token, "{")) depth++;
            else if (IsMark(token, ")") || IsMark(token, "]") || IsMark(token, "}")) depth--;
            bool ends = depth == 0;
            if (!ends && !(depth == 1 && IsMark(token, ","))) continue;
            var span = Trimmed(start, token.Start);
            if (!ends || span.Length > 0 || arguments.Count > 0) arguments.Add(span);
            start = token.End;
            if (!ends) continue;
            close = token.Start;
            return arguments;
        }
        return null;
    }

    public IEnumerable<Token> TokensIn(TextSpan span) => _tokens.Where(token => token.Start >= span.Start && token.End <= span.End);

    public static bool IsMark(Token token, string text) => token.Kind == TokenKind.Punctuator && token.Text == text;

    private int IndexAt(int offset) => _tokens.FindIndex(token => token.Start <= offset && token.End > offset);

    private TextSpan Trimmed(int start, int end)
    {
        while (start < end && char.IsWhiteSpace(Text[start])) start++;
        while (end > start && char.IsWhiteSpace(Text[end - 1])) end--;
        return new TextSpan(start, end - start);
    }
}
