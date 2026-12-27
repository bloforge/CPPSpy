using System.Runtime.CompilerServices;

namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private readonly string _text;
    private readonly Lexer _lexer;
    private readonly List<Diagnostic> _diagnostics;
    private Token _current;
    private Token _previous;
    private int _lastErrorStart = -1;

    private Parser(string text, int start, int end, List<Diagnostic> diagnostics)
    {
        _text = text;
        _diagnostics = diagnostics;
        _lexer = new Lexer(text, start, end, diagnostics);
        _previous = new Token(TokenKind.EndOfFile, "", start, start);
        _current = _lexer.Next();
    }

    private readonly record struct Snapshot(int Position, Token Current, Token Previous, int Diagnostics, int LastError);

    public static CompilationUnit ParseUnit(string text, List<Diagnostic> diagnostics)
    {
        var parser = new Parser(text, 0, text.Length, diagnostics);
        return parser.ParseCompilationUnit();
    }

    private bool AtEnd => _current.Kind == TokenKind.EndOfFile;

    private bool IsIdentifier => _current.Kind == TokenKind.Identifier;

    private bool Is(string text) => IsAt(_current, text);

    private bool IsContextual(string word) => _current.Kind == TokenKind.Identifier && _current.Text == word;

    private bool IsPredefinedKeyword() => _current.Kind == TokenKind.Keyword && SyntaxKeywords.Predefined.Contains(_current.Text);

    private bool IsTypeKeyword() => Is("class") || Is("struct") || Is("interface") || Is("enum") || Is("delegate");

    private static bool IsAt(Token token, string text) => token.Kind is TokenKind.Punctuator or TokenKind.Keyword && token.Text == text;

    private Token Peek()
    {
        Snapshot snapshot = Save();
        Advance();
        Token next = _current;
        Restore(snapshot);
        return next;
    }

    private bool PeekIs(string text) => IsAt(Peek(), text);

    private bool PeekIsIdentifier() => Peek().Kind == TokenKind.Identifier;

    private Token Advance()
    {
        Token consumed = _current;
        _previous = consumed;
        _current = _lexer.Next();
        return consumed;
    }

    private bool Accept(string text)
    {
        if (!Is(text)) return false;
        Advance();
        return true;
    }

    private bool Expect(string text)
    {
        if (Accept(text)) return true;
        Error(DiagnosticCodes.ExpectedToken, $"expected '{text}'", AfterPrevious());
        return false;
    }

    private string ExpectIdentifier()
    {
        if (IsIdentifier) return Advance().Text;
        Error(DiagnosticCodes.ExpectedIdentifier, "expected identifier", CurrentSpan());
        return "";
    }

    private TextSpan CurrentSpan() => new(_current.Start, _current.End - _current.Start);

    private TextSpan AfterPrevious() => new(_previous.End, 0);

    private TextSpan SpanFrom(int start) => new(start, Math.Max(0, _previous.End - start));

    private void Error(string code, string message, TextSpan span)
    {
        if (span.Start == _lastErrorStart) return;
        _lastErrorStart = span.Start;
        _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, code, message, span));
    }

    private bool TooDeep()
    {
        if (RuntimeHelpers.TryEnsureSufficientExecutionStack()) return false;
        Error(DiagnosticCodes.NestedTooDeeply, "code is nested too deeply", CurrentSpan());
        while (!AtEnd) Advance();
        return true;
    }

    private void NotSupported(string what) => Error(DiagnosticCodes.NotSupported, $"not supported: {what}", CurrentSpan());

    private Snapshot Save() => new(_lexer.Position, _current, _previous, _diagnostics.Count, _lastErrorStart);

    private void Restore(Snapshot snapshot)
    {
        _lexer.Position = snapshot.Position;
        _current = snapshot.Current;
        _previous = snapshot.Previous;
        _lastErrorStart = snapshot.LastError;
        _diagnostics.RemoveRange(snapshot.Diagnostics, _diagnostics.Count - snapshot.Diagnostics);
    }

    private void ExpectCloseAngle()
    {
        if (Is(">"))
        {
            Advance();
            return;
        }
        if (_current.Kind == TokenKind.Punctuator && _current.Text.Length > 1 && _current.Text[0] == '>')
        {
            int start = _current.Start;
            _previous = new Token(TokenKind.Punctuator, ">", start, start + 1);
            _current = new Token(TokenKind.Punctuator, _current.Text[1..], start + 1, _current.End);
            return;
        }
        Error(DiagnosticCodes.ExpectedToken, "expected '>'", AfterPrevious());
    }

    private void SkipBalanced(string open, string close)
    {
        int depth = 0;
        do
        {
            if (Is(open)) depth++;
            else if (Is(close)) depth--;
            Advance();
        }
        while (depth > 0 && !AtEnd);
    }

    private void SkipMember()
    {
        int depth = 0;
        while (!AtEnd)
        {
            if (Is("{")) depth++;
            else if (Is("}"))
            {
                if (depth == 0) return;
                depth--;
                if (depth == 0)
                {
                    Advance();
                    return;
                }
            }
            else if (Is(";") && depth == 0)
            {
                Advance();
                return;
            }
            Advance();
        }
    }
}
