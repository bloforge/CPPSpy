using System.Text;

namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private Expression ParseInterpolatedString()
    {
        Token token = Advance();
        int quote = InterpolatedScanner.StringStart(_text, token.Start, token.End);
        bool verbatim = _text.AsSpan(token.Start, quote - token.Start).Contains('@');
        bool closed = InterpolatedScanner.InterpolatedEnd(_text, quote, verbatim, token.End) == token.End;
        int limit = closed ? token.End - 1 : token.End;
        var parts = new List<Expression>();
        var text = new StringBuilder();
        int textStart = quote + 1;
        int i = quote + 1;
        while (i < limit)
        {
            char c = _text[i];
            if (verbatim && c == '"' && i + 1 < limit && _text[i + 1] == '"')
            {
                text.Append('"');
                i += 2;
            }
            else if (!verbatim && c == '\\')
            {
                AppendEscape(text, ref i, limit);
            }
            else if (c is '{' or '}' && i + 1 < limit && _text[i + 1] == c)
            {
                text.Append(c);
                i += 2;
            }
            else if (c == '{')
            {
                FlushText(parts, text, textStart, i);
                i = AddHole(parts, i, limit);
                textStart = i;
            }
            else
            {
                if (c == '}') Error(DiagnosticCodes.InvalidInterpolation, "unescaped '}' in interpolated string", new TextSpan(i, 1));
                text.Append(c);
                i++;
            }
        }
        FlushText(parts, text, textStart, i);
        return new InterpolatedStringExpression(new TextSpan(token.Start, token.End - token.Start), parts);
    }

    private void AppendEscape(StringBuilder text, ref int index, int limit)
    {
        int escapeStart = index;
        string? decoded = EscapeSequence.Read(_text, ref index, limit);
        if (decoded is null)
        {
            Error(DiagnosticCodes.UnrecognizedEscape, "unrecognized escape sequence", new TextSpan(escapeStart, 2));
            index += 2;
            return;
        }
        text.Append(decoded);
    }

    private static void FlushText(List<Expression> parts, StringBuilder text, int start, int end)
    {
        if (text.Length == 0) return;
        parts.Add(new LiteralExpression(new TextSpan(start, end - start), LiteralKind.String, text.ToString(), ""));
        text.Clear();
    }

    private int AddHole(List<Expression> parts, int open, int limit)
    {
        int close = InterpolatedScanner.HoleEnd(_text, open + 1, limit);
        if (close < 0)
        {
            Error(DiagnosticCodes.InvalidInterpolation, "expected '}' in interpolation", new TextSpan(open, limit - open));
            return limit;
        }
        parts.Add(ParseHole(open, close));
        return close + 1;
    }

    private InterpolationHole ParseHole(int open, int close)
    {
        var hole = new Parser(_text, open + 1, close, _diagnostics);
        Expression value = hole.ParseExpression();
        int? alignment = null;
        if (hole.Accept(","))
        {
            alignment = hole.ConstantAlignment(hole.ParseExpression());
        }
        string? format = null;
        if (hole.Is(":"))
        {
            format = _text[(hole._current.Start + 1)..close];
        }
        else if (!hole.AtEnd)
        {
            hole.Error(DiagnosticCodes.InvalidInterpolation, "invalid interpolation expression", hole.CurrentSpan());
        }
        return new InterpolationHole(new TextSpan(open, close + 1 - open), value, alignment, format);
    }

    private int? ConstantAlignment(Expression expression)
    {
        switch (expression)
        {
            case LiteralExpression { Kind: LiteralKind.Integer, Value: ulong magnitude } when magnitude <= int.MaxValue:
                return (int)magnitude;
            case PrefixExpression { Operator: "-", Operand: LiteralExpression { Kind: LiteralKind.Integer, Value: ulong negative } } when negative <= int.MaxValue:
                return -(int)negative;
            default:
                Error(DiagnosticCodes.InvalidAlignment, "alignment must be a constant integer", expression.Span);
                return null;
        }
    }
}
