using System.Globalization;
using System.Text;

namespace CppSpy.Core.Scripting.Syntax;

internal sealed class Lexer
{
    private static readonly string[] Operators3 = ["<<=", "??=", "...", ">>="];
    private static readonly string[] Operators2 = ["=>", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", ">>", "??", "->", "::"];
    private const string Punctuators = "{}[]().,:;+-*/%&|^!~?<>=";

    private readonly string _text;
    private readonly int _end;
    private readonly List<Diagnostic> _diagnostics;

    public Lexer(string text, int start, int end, List<Diagnostic> diagnostics)
    {
        _text = text;
        _end = end;
        _diagnostics = diagnostics;
        Position = start;
    }

    public int Position { get; set; }

    public Token Next()
    {
        SkipTrivia();
        if (Position >= _end) return new Token(TokenKind.EndOfFile, "", _end, _end);
        int start = Position;
        char c = _text[start];
        int quote = InterpolatedScanner.StringStart(_text, start, _end);
        if (quote >= 0)
        {
            return _text.AsSpan(start, quote - start).Contains('$') ? LexInterpolated(start, quote) : LexString(start, quote);
        }
        if (c == '\'') return LexCharacter(start);
        if (char.IsAsciiDigit(c) || (c == '.' && start + 1 < _end && char.IsAsciiDigit(_text[start + 1]))) return LexNumber(start);
        if (IsIdentifierStart(c) || (c == '@' && start + 1 < _end && IsIdentifierStart(_text[start + 1]))) return LexIdentifier(start);
        return LexPunctuator(start);
    }

    private void SkipTrivia()
    {
        while (Position < _end)
        {
            char c = _text[Position];
            if (char.IsWhiteSpace(c)) Position++;
            else if (c == '/' && Peek(1) == '/') SkipToLineEnd();
            else if (c == '/' && Peek(1) == '*') SkipBlockComment();
            else if (c == '#') SkipToLineEnd();
            else return;
        }
    }

    private void SkipToLineEnd()
    {
        while (Position < _end && _text[Position] != '\n') Position++;
    }

    private void SkipBlockComment()
    {
        int start = Position;
        int close = _text.IndexOf("*/", start + 2, _end - start - 2, StringComparison.Ordinal);
        if (close < 0)
        {
            Error(DiagnosticCodes.UnterminatedComment, "unterminated comment", start, _end - start);
            Position = _end;
            return;
        }
        Position = close + 2;
    }

    private Token LexIdentifier(int start)
    {
        bool verbatim = _text[start] == '@';
        int nameStart = verbatim ? start + 1 : start;
        int i = nameStart + 1;
        while (i < _end && IsIdentifierPart(_text[i])) i++;
        string name = _text[nameStart..i];
        Position = i;
        bool keyword = !verbatim && SyntaxKeywords.All.Contains(name);
        return new Token(keyword ? TokenKind.Keyword : TokenKind.Identifier, name, start, i);
    }

    private Token LexPunctuator(int start)
    {
        foreach (string op in Operators3)
        {
            if (Matches(start, op)) return Punctuator(start, op);
        }
        foreach (string op in Operators2)
        {
            if (Matches(start, op)) return Punctuator(start, op);
        }
        if (Punctuators.Contains(_text[start])) return Punctuator(start, _text[start].ToString());
        Error(DiagnosticCodes.UnexpectedCharacter, $"unexpected character '{_text[start]}'", start, 1);
        Position = start + 1;
        return new Token(TokenKind.Unknown, _text.Substring(start, 1), start, start + 1);
    }

    private Token Punctuator(int start, string text)
    {
        Position = start + text.Length;
        return new Token(TokenKind.Punctuator, text, start, Position);
    }

    private bool Matches(int start, string op) => start + op.Length <= _end && string.CompareOrdinal(_text, start, op, 0, op.Length) == 0;

    private Token LexString(int start, int quote)
    {
        bool verbatim = _text.AsSpan(start, quote - start).Contains('@');
        int end = InterpolatedScanner.StringEnd(_text, start, _end);
        int closing = end;
        if (end < 0)
        {
            Error(DiagnosticCodes.UnterminatedString, "unterminated string literal", start, LineEnd(start) - start);
            closing = LineEnd(start);
            end = closing;
        }
        else
        {
            closing = end - 1;
        }
        var value = DecodeString(quote + 1, closing, verbatim);
        Position = end < 0 ? closing : end;
        return new Token(TokenKind.String, _text[start..Position], start, Position, value);
    }

    private string DecodeString(int from, int to, bool verbatim)
    {
        var builder = new StringBuilder();
        int i = from;
        while (i < to)
        {
            char c = _text[i];
            if (verbatim)
            {
                builder.Append(c);
                i += c == '"' ? 2 : 1;
                continue;
            }
            if (c != '\\')
            {
                builder.Append(c);
                i++;
                continue;
            }
            int escapeStart = i;
            string? decoded = EscapeSequence.Read(_text, ref i, to);
            if (decoded is null)
            {
                Error(DiagnosticCodes.UnrecognizedEscape, "unrecognized escape sequence", escapeStart, 2);
                i += 2;
                continue;
            }
            builder.Append(decoded);
        }
        return builder.ToString();
    }

    private Token LexInterpolated(int start, int quote)
    {
        bool verbatim = _text.AsSpan(start, quote - start).Contains('@');
        int end = InterpolatedScanner.InterpolatedEnd(_text, quote, verbatim, _end);
        if (end < 0)
        {
            end = LineEnd(start);
            Error(DiagnosticCodes.UnterminatedInterpolation, "unterminated interpolated string", start, end - start);
        }
        Position = end;
        return new Token(TokenKind.InterpolatedString, _text[start..end], start, end);
    }

    private Token LexCharacter(int start)
    {
        int end = InterpolatedScanner.CharEnd(_text, start, _end);
        if (end < 0)
        {
            end = LineEnd(start);
            Error(DiagnosticCodes.InvalidCharacterLiteral, "unterminated character literal", start, end - start);
            Position = end;
            return new Token(TokenKind.Character, _text[start..end], start, end, '\0');
        }
        Position = end;
        string content = _text[(start + 1)..(end - 1)];
        if (content.Length == 0)
        {
            Error(DiagnosticCodes.InvalidCharacterLiteral, "empty character literal", start, end - start);
            return new Token(TokenKind.Character, _text[start..end], start, end, '\0');
        }
        string? value = content[0] == '\\' ? DecodeCharacter(start + 1, end - 1) : content;
        if (value is null || value.Length != 1)
        {
            Error(DiagnosticCodes.InvalidCharacterLiteral, "invalid character literal", start, end - start);
            return new Token(TokenKind.Character, _text[start..end], start, end, '\0');
        }
        return new Token(TokenKind.Character, _text[start..end], start, end, value[0]);
    }

    private string? DecodeCharacter(int from, int to)
    {
        int i = from;
        string? decoded = EscapeSequence.Read(_text, ref i, to);
        return i == to ? decoded : null;
    }

    private Token LexNumber(int start)
    {
        int i = start;
        bool hex = Peek(start, 1) is 'x' or 'X' && _text[start] == '0';
        bool binary = !hex && Peek(start, 1) is 'b' or 'B' && _text[start] == '0';
        bool real = false;
        if (hex || binary)
        {
            i += 2;
            while (i < _end && (IsHexDigit(_text[i]) || _text[i] == '_')) i++;
        }
        else
        {
            i = SkipDigits(i);
            if (i + 1 < _end && _text[i] == '.' && char.IsAsciiDigit(_text[i + 1]))
            {
                real = true;
                i = SkipDigits(i + 1);
            }
            i = SkipExponent(i, ref real);
        }
        int suffixStart = i;
        while (i < _end && char.IsAsciiLetter(_text[i])) i++;
        string suffix = _text[suffixStart..i].ToLowerInvariant();
        Position = i;
        string raw = _text[start..i];
        string digits = raw[..(suffixStart - start)].Replace("_", "", StringComparison.Ordinal);
        if (!hex && !binary && (real || suffix is "f" or "d" or "m"))
        {
            return RealToken(start, i, digits, suffix);
        }
        return IntegerToken(start, i, digits, suffix, hex, binary);
    }

    private Token RealToken(int start, int end, string digits, string suffix)
    {
        bool valid = suffix is "" or "d" or "f" or "m";
        object? value = null;
        if (valid && suffix == "f" && float.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out float single)) value = single;
        else if (valid && suffix == "m" && decimal.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal money)) value = money;
        else if (valid && suffix is "" or "d" && double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) value = number;
        if (value is null)
        {
            Error(DiagnosticCodes.InvalidNumericLiteral, "invalid numeric literal", start, end - start);
            value = 0d;
        }
        return new Token(TokenKind.Real, _text[start..end], start, end, value, suffix);
    }

    private Token IntegerToken(int start, int end, string digits, string suffix, bool hex, bool binary)
    {
        int radix = hex ? 16 : binary ? 2 : 10;
        string body = hex || binary ? digits[2..] : digits;
        if (body.Length == 0)
        {
            Error(DiagnosticCodes.InvalidNumericLiteral, "invalid numeric literal", start, end - start);
            return new Token(TokenKind.Integer, _text[start..end], start, end, 0UL, "");
        }
        string normalized = suffix switch
        {
            "" => "",
            "u" or "l" => suffix,
            "ul" or "lu" => "ul",
            _ => "?",
        };
        if (normalized == "?")
        {
            Error(DiagnosticCodes.InvalidNumericLiteral, "invalid numeric literal", start, end - start);
            return new Token(TokenKind.Integer, _text[start..end], start, end, 0UL, "");
        }
        if (!TryParseInteger(body, radix, out ulong value))
        {
            Error(DiagnosticCodes.IntegerTooLarge, "integer literal is too large", start, end - start);
            value = 0;
        }
        return new Token(TokenKind.Integer, _text[start..end], start, end, value, normalized);
    }

    private static bool TryParseInteger(string digits, int radix, out ulong value)
    {
        value = 0;
        if (digits.Length == 0) return false;
        foreach (char c in digits)
        {
            int digit = DigitValue(c);
            if (digit < 0 || digit >= radix) return false;
            if (value > (ulong.MaxValue - (ulong)digit) / (ulong)radix) return false;
            value = value * (ulong)radix + (ulong)digit;
        }
        return true;
    }

    private static int DigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private int SkipDigits(int i)
    {
        while (i < _end && (char.IsAsciiDigit(_text[i]) || _text[i] == '_')) i++;
        return i;
    }

    private int SkipExponent(int i, ref bool real)
    {
        if (i >= _end || _text[i] is not ('e' or 'E')) return i;
        int j = i + 1;
        if (j < _end && _text[j] is '+' or '-') j++;
        if (j >= _end || !char.IsAsciiDigit(_text[j])) return i;
        real = true;
        return SkipDigits(j);
    }

    private static bool IsHexDigit(char c) => char.IsAsciiHexDigit(c);

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private char Peek(int offset) => Peek(Position, offset);

    private char Peek(int start, int offset) => start + offset < _end ? _text[start + offset] : '\0';

    private int LineEnd(int from)
    {
        int i = from;
        while (i < _end && _text[i] != '\n') i++;
        return i;
    }

    private void Error(string code, string message, int start, int length) =>
        _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, code, message, new TextSpan(start, length)));
}
