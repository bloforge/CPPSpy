using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Completion;

public static class ScriptCompletion
{
    private const string Marker = "cppspy__cursor";
    private const int MaxInfo = 4;
    private static readonly string[] Endings = { ";", "();", " cppspy__name;" };

    public static CompletionList At(Il2CppProgram program, string text, int offset) => At(new ScriptSymbols(program), text, offset);

    public static SignatureList? SignaturesAt(Il2CppProgram program, string text, int offset) => SignaturesAt(new ScriptSymbols(program), text, offset);

    public static string? InfoAt(Il2CppProgram program, string text, int offset) => InfoAt(new ScriptSymbols(program), text, offset);

    internal static string? InfoAt(ScriptSymbols symbols, string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int start = offset, end = offset;
        while (start > 0 && IsNamePart(text[start - 1])) start--;
        while (end < text.Length && IsNamePart(text[end])) end++;
        if (start == end || char.IsDigit(text[start]) || CursorContext.At(text, end) is not { } cursor || cursor.Start != start) return null;
        string name = text[start..end];
        var details = (Find(symbols, text, start, end, cursor.AfterNew, null) ?? Array.Empty<CompletionItem>())
            .Where(item => item.Text == name && item.Kind != CompletionKind.Keyword)
            .Select(item => item.Detail).Distinct(StringComparer.Ordinal).Take(MaxInfo).ToList();
        return details.Count == 0 ? null : string.Join("\n", details);
    }

    private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character == '_';

    internal static CompletionList At(ScriptSymbols symbols, string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        if (CursorContext.At(text, offset) is not { } cursor) return CompletionList.Empty(offset);
        var found = Find(symbols, text, cursor.Start, offset, cursor.AfterNew, null);
        if (found is null) return CompletionList.Empty(offset);
        var items = found.GroupBy(item => item.Text, StringComparer.Ordinal).Select(Merge).ToList();
        var list = new CompletionList(cursor.Start, offset - cursor.Start, items);
        return list with { Items = list.Matching(cursor.Prefix) };
    }

    internal static IReadOnlyList<CompletionItem> Visible(ScriptSymbols symbols, string text, int start, int end) =>
        Find(symbols, text, start, end, CursorContext.At(text, start)?.AfterNew == true, null) ?? Array.Empty<CompletionItem>();

    private static CompletionItem Merge(IGrouping<string, CompletionItem> named)
    {
        var item = named.First();
        int others = named.Where(other => other.Kind == item.Kind).Select(other => other.Detail).Distinct(StringComparer.Ordinal).Count() - 1;
        return item.Kind == CompletionKind.Method && others > 0 ? item with { Detail = $"{item.Detail} (+{others})" } : item;
    }

    internal static SignatureList? SignaturesAt(ScriptSymbols symbols, string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        if (CursorContext.CallAt(text, offset) is not { } call) return null;
        string name = text[call.NameStart..call.Open].Trim();
        bool created = CursorContext.At(text, call.NameStart)?.AfterNew == true;
        var found = Find(symbols, text, call.NameStart, offset, created, name);
        return found is { Count: > 0 } ? new SignatureList(call.Open + 1, call.Argument, found.Select(item => item.Detail).Distinct().ToList()) : null;
    }

    private static IReadOnlyList<CompletionItem>? Find(ScriptSymbols symbols, string text, int start, int end, bool created, string? signaturesOf)
    {
        foreach (string ending in created ? Endings.Reverse() : Endings)
        {
            var tree = SyntaxTree.Parse(string.Concat(text.AsSpan(0, start), Marker, ending, text.AsSpan(end)));
            if (Binder.Complete(tree, symbols, new CursorQuery(Marker, start, created, signaturesOf)) is { } items) return items;
        }
        return null;
    }
}
