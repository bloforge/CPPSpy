using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxLexerTests
{
    private static (List<Token> Tokens, List<Diagnostic> Diagnostics) Lex(string text)
    {
        var diagnostics = new List<Diagnostic>();
        var lexer = new Lexer(text, 0, text.Length, diagnostics);
        var tokens = new List<Token>();
        while (true)
        {
            Token token = lexer.Next();
            if (token.Kind == TokenKind.EndOfFile) break;
            tokens.Add(token);
        }
        return (tokens, diagnostics);
    }

    private static Token Single(string text)
    {
        var (tokens, diagnostics) = Lex(text);
        Assert.Empty(diagnostics);
        return Assert.Single(tokens);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("int")]
    [InlineData("nuint")]
    [InlineData("void")]
    public void KeywordsAreKeywordTokens(string word) => Assert.Equal(TokenKind.Keyword, Single(word).Kind);

    [Theory]
    [InlineData("var")]
    [InlineData("get")]
    [InlineData("partial")]
    [InlineData("nameof")]
    [InlineData("_x1")]
    [InlineData("Émile")]
    public void ContextualWordsAreIdentifiers(string word) => Assert.Equal(TokenKind.Identifier, Single(word).Kind);

    [Fact]
    public void VerbatimIdentifierDropsAtSignAndIsNeverAKeyword()
    {
        Token token = Single("@class");
        Assert.Equal(TokenKind.Identifier, token.Kind);
        Assert.Equal("class", token.Text);
        Assert.Equal(0, token.Start);
        Assert.Equal(6, token.End);
    }

    [Fact]
    public void SpansCoverTheTokenText()
    {
        var (tokens, _) = Lex("  foo  +  bar ");
        Assert.Equal(new[] { (2, 5), (7, 8), (10, 13) }, tokens.Select(t => (t.Start, t.End)).ToArray());
    }

    [Theory]
    [InlineData("42", 42UL, "")]
    [InlineData("0x2A", 42UL, "")]
    [InlineData("0b101010", 42UL, "")]
    [InlineData("1_000", 1000UL, "")]
    [InlineData("42u", 42UL, "u")]
    [InlineData("42L", 42UL, "l")]
    [InlineData("42UL", 42UL, "ul")]
    [InlineData("42lu", 42UL, "ul")]
    [InlineData("0xFFFFFFFF", 4294967295UL, "")]
    [InlineData("18446744073709551615", ulong.MaxValue, "")]
    public void ParsesIntegerLiterals(string text, ulong value, string suffix)
    {
        Token token = Single(text);
        Assert.Equal(TokenKind.Integer, token.Kind);
        Assert.Equal(value, token.Value);
        Assert.Equal(suffix, token.Suffix);
    }

    [Fact]
    public void IntegerLiteralTooLargeIsAnError()
    {
        var (_, diagnostics) = Lex("18446744073709551616");
        Assert.Equal(DiagnosticCodes.IntegerTooLarge, Assert.Single(diagnostics).Code);
    }

    [Theory]
    [InlineData("42x")]
    [InlineData("1uu")]
    [InlineData("0x")]
    public void InvalidIntegerSuffixIsAnError(string text)
    {
        var (_, diagnostics) = Lex(text);
        Assert.Contains(diagnostics, d => d.Code == DiagnosticCodes.InvalidNumericLiteral);
    }

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData("2e3", 2000.0)]
    [InlineData(".25", 0.25)]
    [InlineData("1.5e-2", 0.015)]
    [InlineData("3d", 3.0)]
    public void ParsesDoubleLiterals(string text, double value)
    {
        Token token = Single(text);
        Assert.Equal(TokenKind.Real, token.Kind);
        Assert.Equal(value, Assert.IsType<double>(token.Value));
    }

    [Fact]
    public void FloatSuffixMakesASingle()
    {
        Token token = Single("1.5f");
        Assert.Equal(1.5f, Assert.IsType<float>(token.Value));
        Assert.Equal("f", token.Suffix);
    }

    [Fact]
    public void DecimalSuffixMakesADecimal()
    {
        Token token = Single("12.25m");
        Assert.Equal(12.25m, Assert.IsType<decimal>(token.Value));
    }

    [Fact]
    public void MemberAccessOnIntegerIsNotARealNumber()
    {
        var (tokens, diagnostics) = Lex("1.ToString");
        Assert.Empty(diagnostics);
        Assert.Equal(new[] { TokenKind.Integer, TokenKind.Punctuator, TokenKind.Identifier }, tokens.Select(t => t.Kind).ToArray());
    }

    [Fact]
    public void FloatLiteralOverflowIsAnError()
    {
        var (_, diagnostics) = Lex("1e400m");
        Assert.Contains(diagnostics, d => d.Code == DiagnosticCodes.InvalidNumericLiteral);
    }

    [Theory]
    [InlineData("'a'", 'a')]
    [InlineData(@"'\n'", '\n')]
    [InlineData(@"'\''", '\'')]
    [InlineData(@"'\\'", '\\')]
    [InlineData(@"'\0'", '\0')]
    [InlineData(@"'\u0041'", 'A')]
    [InlineData(@"'\x41'", 'A')]
    public void ParsesCharacterLiterals(string text, char value)
    {
        Token token = Single(text);
        Assert.Equal(TokenKind.Character, token.Kind);
        Assert.Equal(value, token.Value);
    }

    [Theory]
    [InlineData("''", "empty character literal")]
    [InlineData("'ab'", "invalid character literal")]
    [InlineData("'a", "unterminated character literal")]
    public void CharacterLiteralErrors(string text, string message)
    {
        var (_, diagnostics) = Lex(text);
        Assert.Contains(diagnostics, d => d.Code == DiagnosticCodes.InvalidCharacterLiteral && d.Message == message);
    }

    [Theory]
    [InlineData(@"""hello""", "hello")]
    [InlineData(@"""a\tb""", "a\tb")]
    [InlineData(@"""quote \"" here""", "quote \" here")]
    [InlineData(@"""\u00e9\x41""", "\u00e9A")]
    [InlineData(@"""""", "")]
    public void ParsesRegularStrings(string text, string value)
    {
        Token token = Single(text);
        Assert.Equal(TokenKind.String, token.Kind);
        Assert.Equal(value, token.Value);
    }

    [Fact]
    public void ParsesVerbatimStringsWithDoubledQuotesAndNoEscapes()
    {
        Token token = Single("@\"C:\\dir \"\"x\"\" \nline\"");
        Assert.Equal("C:\\dir \"x\" \nline", token.Value);
    }

    [Fact]
    public void UnterminatedStringStopsAtLineEnd()
    {
        var (tokens, diagnostics) = Lex("\"abc\nint");
        Assert.Equal(DiagnosticCodes.UnterminatedString, Assert.Single(diagnostics).Code);
        Assert.Equal(new[] { TokenKind.String, TokenKind.Keyword }, tokens.Select(t => t.Kind).ToArray());
    }

    [Fact]
    public void UnknownEscapeIsReportedAndSkipped()
    {
        var (tokens, diagnostics) = Lex(@"""a\qb""");
        Assert.Equal(DiagnosticCodes.UnrecognizedEscape, Assert.Single(diagnostics).Code);
        Assert.Equal("ab", Assert.Single(tokens).Value);
    }

    [Fact]
    public void InterpolatedStringIsOneToken()
    {
        Token token = Single(@"$""x = {(a ? ""p"" : ""q"")} {{ok}}""");
        Assert.Equal(TokenKind.InterpolatedString, token.Kind);
        Assert.Equal(0, token.Start);
        Assert.Equal(@"$""x = {(a ? ""p"" : ""q"")} {{ok}}""".Length, token.End);
    }

    [Theory]
    [InlineData("$@\"a \"\"b\"\" {c:N2}\"")]
    [InlineData(@"@$""{d,-5}""")]
    [InlineData(@"$""{ new[] { ""}"" } }""")]
    public void InterpolatedStringsWithNestedQuotesEndWhereTheyShould(string text)
    {
        Token token = Single(text);
        Assert.Equal(TokenKind.InterpolatedString, token.Kind);
        Assert.Equal(text.Length, token.End);
    }

    [Fact]
    public void UnterminatedInterpolatedStringIsAnError()
    {
        var (_, diagnostics) = Lex("$\"abc {x");
        Assert.Equal(DiagnosticCodes.UnterminatedInterpolation, Assert.Single(diagnostics).Code);
    }

    [Fact]
    public void GreaterThanRunsStayAsOneTokenForTheParserToSplit()
    {
        var (tokens, _) = Lex("a >> b >= c >>= d");
        Assert.Equal(new[] { ">>", ">=", ">>=" }, tokens.Where(t => t.Text.StartsWith('>')).Select(t => t.Text).ToArray());
    }

    [Theory]
    [InlineData("=>", "=>")]
    [InlineData("??=", "??=")]
    [InlineData("::", "::")]
    [InlineData("!=", "!=")]
    [InlineData("<<=", "<<=")]
    public void LexesMultiCharacterPunctuators(string text, string expected) => Assert.Equal(expected, Single(text).Text);

    [Fact]
    public void CommentsAndPreprocessorLinesAreTrivia()
    {
        var (tokens, diagnostics) = Lex("a // line\n/* block */ b\n#pragma warning disable\nc");
        Assert.Empty(diagnostics);
        Assert.Equal(new[] { "a", "b", "c" }, tokens.Select(t => t.Text).ToArray());
    }

    [Fact]
    public void UnterminatedBlockCommentIsAnError()
    {
        var (_, diagnostics) = Lex("a /* never closed");
        Assert.Equal(DiagnosticCodes.UnterminatedComment, Assert.Single(diagnostics).Code);
    }

    [Fact]
    public void UnexpectedCharacterIsReportedOnceAndLexingContinues()
    {
        var (tokens, diagnostics) = Lex("a ` b");
        Assert.Equal(DiagnosticCodes.UnexpectedCharacter, Assert.Single(diagnostics).Code);
        Assert.Equal(new[] { "a", "`", "b" }, tokens.Select(t => t.Text).ToArray());
    }

    [Fact]
    public void EndOfFileTokenSitsAtTheEnd()
    {
        var lexer = new Lexer("ab", 0, 2, []);
        lexer.Next();
        Token end = lexer.Next();
        Assert.Equal(TokenKind.EndOfFile, end.Kind);
        Assert.Equal(2, end.Start);
    }
}
