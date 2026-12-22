using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

public static class ScriptRestore
{
    public static string Restore(string saved, string recovered)
    {
        var before = ScriptChanges.Members(recovered).ToDictionary(entry => entry.Key, entry => entry.Member, StringComparer.Ordinal);
        var members = ScriptChanges.Members(saved);
        var types = members.Where(entry => entry.Member is TypeDeclaration).ToList();
        string newline = recovered.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var edits = new List<(int Start, int Length, string Text)>();
        int insertedEnd = -1;
        foreach (var (key, member) in members)
        {
            if (member.Span.Start < insertedEnd) continue;
            if (member is TypeDeclaration && before.ContainsKey(key)) continue;
            string text = Slice(saved, member.Span).ReplaceLineEndings(newline);
            if (before.TryGetValue(key, out var old))
            {
                edits.Add((old.Span.Start, old.Span.Length, text));
                continue;
            }
            insertedEnd = member.Span.Start + member.Span.Length;
            string line = Indent(saved, member.Span.Start) + text + newline;
            edits.Add(Parent(types, member) is { } parent && before.TryGetValue(parent, out var owner)
                ? (BeforeClose(recovered, owner.Span), 0, line)
                : (recovered.Length, 0, newline + line));
        }
        return Apply(recovered, edits);
    }

    private static string? Parent(List<(string Key, MemberDeclaration Member)> types, MemberDeclaration member)
    {
        string? parent = null;
        int start = -1;
        foreach (var (key, type) in types)
        {
            if (ReferenceEquals(type, member) || type.Span.Start <= start || !Contains(type.Span, member.Span)) continue;
            parent = key;
            start = type.Span.Start;
        }
        return parent;
    }

    private static bool Contains(TextSpan outer, TextSpan inner) =>
        inner.Start >= outer.Start && inner.Start + inner.Length <= outer.Start + outer.Length;

    private static int BeforeClose(string text, TextSpan span)
    {
        int close = Math.Min(span.Start + span.Length, text.Length) - 1;
        if (close < 0 || text[close] != '}') return Math.Max(close + 1, 0);
        int lineStart = close;
        while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t') lineStart--;
        return lineStart > 0 && text[lineStart - 1] == '\n' ? lineStart : close;
    }

    private static string Indent(string text, int offset)
    {
        int start = offset;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return text[start..offset];
    }

    private static string Slice(string text, TextSpan span) =>
        span.Start >= text.Length ? "" : text.Substring(span.Start, Math.Min(span.Length, text.Length - span.Start));

    private static string Apply(string text, List<(int Start, int Length, string Text)> edits)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        int position = 0;
        foreach (var edit in edits.OrderBy(edit => edit.Start))
        {
            if (edit.Start < position) continue;
            builder.Append(text, position, edit.Start - position).Append(edit.Text);
            position = edit.Start + edit.Length;
        }
        return builder.Append(text, position, text.Length - position).ToString();
    }
}
