using System.Text.RegularExpressions;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

internal static class SyntaxFixes
{
    private static readonly Regex Expected = new(@"^expected '(?<token>[^']+)'$", RegexOptions.CultureInvariant);

    public static IEnumerable<ScriptFix> For(FixContext context)
    {
        var span = context.Span;
        foreach (var fix in Keywords(context)) yield return fix;
        foreach (var fix in Quotes(context)) yield return fix;
        if (Expected.Match(context.Error.Message) is { Success: true } match && match.Groups["token"].Value is var token && token.Length == 1)
            yield return new ScriptFix($"add the missing {token}", new TextSpan(span.Start, 0), token == "}" ? context.NewLine + token : token, IsSure: true);
        if (context.TokenAt(span.Start) is { } stray && stray.Text is "}" or ")" or "]" or ";" or ",")
            yield return new ScriptFix($"remove the extra {stray.Text}", new TextSpan(stray.Start, stray.End - stray.Start), "");
        if (context.Error.Code == DiagnosticCodes.UnexpectedCharacter && context.Marked is { Length: 1 } character)
            yield return new ScriptFix($"remove the {character}", span, "");
        if (context.Error.Code == DiagnosticCodes.UnrecognizedEscape && context.Marked is { Length: 2 } escape && escape[0] == '\\')
            yield return new ScriptFix($"write \\\\ for a backslash: \\{escape}", span, "\\" + escape, IsSure: true);
        if (context.Error.Code == DiagnosticCodes.UnterminatedComment && context.Text.IndexOfAny(['\r', '\n'], span.Start) is var end and > 0)
            yield return new ScriptFix("close the comment with */", new TextSpan(end, 0), " */");
        if (context.Error.Code != DiagnosticCodes.InvalidStatement) yield break;
        foreach (var fix in Statements(context)) yield return fix;
    }

    public static IEnumerable<ScriptFix> Statements(FixContext context)
    {
        var span = context.Span;
        if (context.TokensIn(span).FirstOrDefault(token => FixContext.IsMark(token, "==")) is { Text: not null } compare)
            yield return new ScriptFix("use one = to set the value", new TextSpan(compare.Start, 2), "=", IsSure: true);
        string call = context.TokenAfter(span.End) is { } next && FixContext.IsMark(next, ";") ? "()" : "();";
        yield return new ScriptFix($"call it: {context.Marked}()", new TextSpan(span.End, 0), call, IsSure: true);
        if (context.LastName(span) is not { } name || name.End != span.End) yield break;
        foreach (var fix in NameFixes.Similar(context, name))
            yield return fix with { Title = fix.Title.TrimEnd('?') + "()?", Text = fix.Text + call };
    }

    private static IEnumerable<ScriptFix> Keywords(FixContext context)
    {
        foreach (var found in new[] { context.StatementStart(context.Span.Start), context.TokenBefore(context.Span.Start), context.TokenAt(context.Span.Start), context.TokenBefore(context.TokenBefore(context.Span.Start)?.Start ?? 0) })
        {
            if (found is not { Kind: TokenKind.Identifier } token) continue;
            string lower = token.Text.ToLowerInvariant();
            if (lower != token.Text && SyntaxKeywords.All.Contains(lower))
                yield return new ScriptFix($"write {token.Text} as {lower}", new TextSpan(token.Start, token.End - token.Start), lower, IsSure: true);
        }
    }

    private static IEnumerable<ScriptFix> Quotes(FixContext context)
    {
        int start = context.Text.LastIndexOf('\n', Math.Max(0, Math.Min(context.Span.Start, context.Text.Length) - 1)) + 1;
        int end = context.Text.IndexOfAny(['\r', '\n'], Math.Min(context.Span.Start, context.Text.Length));
        var line = new TextSpan(start, (end < 0 ? context.Text.Length : end) - start);
        string text = context.Slice(line);
        if (text.IndexOfAny(['\u201C', '\u201D', '\u201E']) >= 0)
            yield return new ScriptFix("use normal quotes \"", line, text.Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u201E', '"'), IsSure: true);
        if (context.Error.Code == DiagnosticCodes.InvalidCharacterLiteral && context.Marked is { Length: > 2 } marked && marked[0] == '\'' && marked[^1] == '\'')
            yield return new ScriptFix("use \" for text", context.Span, "\"" + marked[1..^1] + "\"", IsSure: true);
        if (context.Error.Code != DiagnosticCodes.UnterminatedString) yield break;
        string rest = context.Marked;
        int tail = rest.TrimEnd(' ', '\t', ';', ')').Length;
        if (tail < rest.Length) yield return new ScriptFix("add the missing \"", new TextSpan(context.Span.Start + tail, 0), "\"", IsSure: true);
        else yield return new ScriptFix("add the missing \"", new TextSpan(context.Span.End, 0), "\"", IsSure: true);
    }
}
