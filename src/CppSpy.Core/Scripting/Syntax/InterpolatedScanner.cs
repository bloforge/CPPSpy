namespace CppSpy.Core.Scripting.Syntax;

internal static class InterpolatedScanner
{
    public static int StringStart(string text, int index, int limit)
    {
        if (index >= limit) return -1;
        if (text[index] == '"') return index;
        if (text[index] == '@' && index + 1 < limit && text[index + 1] == '"') return index + 1;
        if (text[index] is '$' or '@') return QuoteAfterPrefix(text, index, limit);
        return -1;
    }

    public static int StringEnd(string text, int index, int limit)
    {
        int quote = StringStart(text, index, limit);
        if (quote < 0) return -1;
        var prefix = text.AsSpan(index, quote - index);
        bool verbatim = prefix.Contains('@');
        return prefix.Contains('$') ? InterpolatedEnd(text, quote, verbatim, limit) : PlainEnd(text, quote, verbatim, limit);
    }

    public static int InterpolatedEnd(string text, int quote, bool verbatim, int limit)
    {
        int i = quote + 1;
        while (i < limit)
        {
            char c = text[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < limit && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (c == '\n' && !verbatim) return -1;
            if (c == '\\' && !verbatim)
            {
                i += 2;
                continue;
            }
            if (c == '{' && i + 1 < limit && text[i + 1] == '{' || c == '}' && i + 1 < limit && text[i + 1] == '}')
            {
                i += 2;
                continue;
            }
            if (c == '}') return -1;
            if (c != '{')
            {
                i++;
                continue;
            }
            int close = HoleEnd(text, i + 1, limit);
            if (close < 0) return -1;
            i = close + 1;
        }
        return -1;
    }

    public static int HoleEnd(string text, int start, int limit)
    {
        int depth = 0;
        int i = start;
        while (i < limit)
        {
            char c = text[i];
            if (StringStart(text, i, limit) is var quote && quote >= 0)
            {
                int end = StringEnd(text, i, limit);
                if (end < 0) return -1;
                i = end;
                continue;
            }
            if (c == '\'')
            {
                int end = CharEnd(text, i, limit);
                if (end < 0) return -1;
                i = end;
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == '}')
            {
                if (depth == 0) return i;
                depth--;
            }
            i++;
        }
        return -1;
    }

    public static int CharEnd(string text, int index, int limit)
    {
        int i = index + 1;
        while (i < limit && text[i] != '\'' && text[i] != '\n')
        {
            i += text[i] == '\\' ? 2 : 1;
        }
        return i < limit && text[i] == '\'' ? i + 1 : -1;
    }

    private static int PlainEnd(string text, int quote, bool verbatim, int limit)
    {
        int i = quote + 1;
        while (i < limit)
        {
            char c = text[i];
            if (c == '"')
            {
                if (verbatim && i + 1 < limit && text[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            if (c == '\n' && !verbatim) return -1;
            i += c == '\\' && !verbatim ? 2 : 1;
        }
        return -1;
    }

    private static int QuoteAfterPrefix(string text, int index, int limit)
    {
        int i = index;
        int dollars = 0;
        int ats = 0;
        while (i < limit && (text[i] == '$' || text[i] == '@'))
        {
            if (text[i] == '$') dollars++;
            else ats++;
            i++;
        }
        return dollars == 1 && ats <= 1 && i < limit && text[i] == '"' ? i : -1;
    }
}
