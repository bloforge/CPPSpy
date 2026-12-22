using CppSpy.Core.Scripting.Completion;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

internal static class NameFixes
{
    private const int MaxNames = 4, MaxUsings = 3, CloseScore = 10;

    public static IEnumerable<ScriptFix> For(FixContext context)
    {
        bool member = context.Error.Code is "CS1061" or "CS0117";
        if ((member || context.Error.Message.Contains('.') ? context.LastName(context.Span) : context.FirstName(context.Span)) is not { } token) yield break;
        if (!member && context.Error.Code == "CS0103") token = context.FirstName(context.Span)!.Value;
        if (!member)
            foreach (var fix in Usings(context, token.Text)) yield return fix;
        foreach (var fix in Similar(context, token)) yield return fix;
        if (member || context.Error.Code != "CS0103") yield break;
        var next = context.TokenAfter(token.End);
        if (next is { } equals && FixContext.IsMark(equals, "=") && context.StartsStatement(token.Start))
            yield return new ScriptFix($"create a new variable called {token.Text}", new TextSpan(token.Start, 0), "var ");
        if (next is not { } open || !FixContext.IsMark(open, "(")) yield break;
        yield return new ScriptFix($"add the missing new: new {token.Text}(...)", new TextSpan(token.Start, 0), "new ", IsSure: true);
        if (context.ArgumentsAfter(token.End, out _) is { Count: 0 } && NewMethod(context, token) is { } method) yield return method;
    }

    public static IEnumerable<ScriptFix> Similar(FixContext context, Token token)
    {
        var ranked = ScriptCompletion.Visible(context.Symbols, context.Text, token.Start, token.End)
            .Select(item => (item.Text, item.Kind, Score: NameDistance.Score(token.Text, item.Text)))
            .Where(item => item.Score is not null)
            .OrderBy(item => item.Score).ThenBy(item => item.Kind)
            .DistinctBy(item => item.Text)
            .Take(MaxNames).ToList();
        bool exact = ranked.Count > 0 && ranked[0].Score == 0;
        foreach (var (text, _, score) in ranked)
            if (!exact || score <= CloseScore)
                yield return new ScriptFix($"did you mean {text}?", new TextSpan(token.Start, token.End - token.Start), text) { CanReveal = true, IsClose = score <= CloseScore };
    }

    private static IEnumerable<ScriptFix> Usings(FixContext context, string name)
    {
        var namespaces = context.Symbols.Program.Types
            .Where(type => type.DeclaringIndex < 0 && type.Namespace.Length > 0 && type.Name == name)
            .Select(type => type.Namespace).Distinct(StringComparer.Ordinal)
            .OrderByDescending(ns => ns.StartsWith("UnityEngine", StringComparison.Ordinal)).ThenBy(ns => ns.Length)
            .Take(MaxUsings).ToList();
        foreach (string ns in namespaces)
            yield return new ScriptFix($"add using {ns}; so {name} is found", new TextSpan(0, 0), $"using {ns};{context.NewLine}", IsSure: namespaces.Count == 1) { CanReveal = true };
    }

    private static ScriptFix? NewMethod(FixContext context, Token token)
    {
        var root = SyntaxTree.Parse(context.Text).Root;
        var owner = root.Types.Concat(root.Namespaces.SelectMany(space => space.Types)).OfType<ClassDeclaration>()
            .FirstOrDefault(type => type.Span.Start <= token.Start && type.Span.End >= token.End);
        if (owner is null || owner.Span.Length == 0 || context.Text[owner.Span.End - 1] != '}') return null;
        string line = context.NewLine;
        return new ScriptFix($"create an empty method called {token.Text}", new TextSpan(owner.Span.End - 1, 0),
            $"{line}    public void {token.Text}(){line}    {{{line}    }}{line}");
    }
}
