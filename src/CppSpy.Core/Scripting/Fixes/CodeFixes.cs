using CppSpy.Core.Scripting.Completion;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

internal static class CodeFixes
{
    private const int MaxOwners = 3;

    public static IEnumerable<ScriptFix> For(FixContext context) => context.Error.Code switch
    {
        "CS0161" => MissingReturn(context),
        "CS0126" => [new ScriptFix("return a default value", context.Span, "return default;", IsSure: true)],
        "CS0127" => [new ScriptFix("return without a value", context.Span, "return;")],
        "CS0120" => Instance(context),
        "CS0176" => StaticMember(context),
        "CS0128" => Duplicate(context),
        "CS1612" => Copy(context),
        "CS1501" => Arguments(context),
        "CS0201" => SyntaxFixes.Statements(context),
        "CS0163" => [new ScriptFix("add a break so it stops here", new TextSpan(context.Span.End, 0), " break;", IsSure: true)],
        "CS0119" => [new ScriptFix($"create a new {context.Marked}", context.Span, $"new {context.Marked}()")],
        "CS0139" => Leave(context),
        "CS0501" => Body(context),
        "SC0001" => Supported(context),
        _ => [],
    };

    private static IEnumerable<ScriptFix> MissingReturn(FixContext context)
    {
        int brace = context.Text.LastIndexOf('}', Math.Min(context.Span.End, context.Text.Length) - 1);
        if (brace <= context.Span.Start) yield break;
        int line = context.Text.LastIndexOf('\n', brace) + 1;
        string indent = context.Text[line..brace];
        yield return string.IsNullOrWhiteSpace(indent)
            ? new ScriptFix("return a default value at the end", new TextSpan(line, 0), $"{indent}    return default;{context.NewLine}", IsSure: true)
            : new ScriptFix("return a default value at the end", new TextSpan(brace, 0), "return default; ", IsSure: true);
    }

    private static IEnumerable<ScriptFix> Leave(FixContext context)
    {
        if (context.TokenAt(context.Span.Start) is { Text: "break" or "continue" } token)
            yield return new ScriptFix("use return to leave the method", new TextSpan(token.Start, token.End - token.Start), "return");
    }

    private static IEnumerable<ScriptFix> Body(FixContext context)
    {
        var end = context.TokensIn(context.Span).LastOrDefault();
        if (FixContext.IsMark(end, ";"))
            yield return new ScriptFix("give it an empty body", new TextSpan(end.Start, end.End - end.Start), " { }", IsSure: true) { CanReveal = true };
    }

    private static IEnumerable<ScriptFix> Instance(FixContext context)
    {
        if (context.LastName(context.Span) is not { } member || member.Start <= context.Span.Start) yield break;
        var target = new TextSpan(context.Span.Start, member.Start - 1 - context.Span.Start);
        string type = context.Slice(target);
        yield return new ScriptFix($"use the {type} on this object", target, $"GetComponent<{type}>()");
        yield return new ScriptFix($"find a {type} in the scene", target, $"Object.FindObjectOfType<{type}>()");
        yield return new ScriptFix($"find a {type} in the scene", target, $"Object.FindFirstObjectByType<{type}>()");
    }

    private static IEnumerable<ScriptFix> StaticMember(FixContext context)
    {
        if (context.LastName(context.Span) is not { } member || member.Start <= context.Span.Start) yield break;
        var target = new TextSpan(context.Span.Start, member.Start - 1 - context.Span.Start);
        var program = context.Symbols.Program;
        var owners = program.Methods.Where(method => method is { IsStatic: true } && method.Name == member.Text).Select(method => method.TypeIndex).Distinct().Take(MaxOwners);
        foreach (int owner in owners)
            yield return new ScriptFix($"call it on the class: {program.Types[owner].Name}.{member.Text}", target, program.TypeName(owner));
    }

    private static IEnumerable<ScriptFix> Duplicate(FixContext context)
    {
        if (context.LastName(context.Span) is null || context.FirstName(context.Span) is not { } name || context.StatementAt(name.Start) is not { } statement) yield break;
        if (name.Start > statement.Start)
            yield return new ScriptFix($"change the {name.Text} you already have", new TextSpan(statement.Start, name.Start - statement.Start), "");
        yield return new ScriptFix($"call this one {name.Text}2", new TextSpan(name.Start, name.End - name.Start), name.Text + "2");
    }

    private static IEnumerable<ScriptFix> Copy(FixContext context)
    {
        if (context.StatementAt(context.Span.Start) is not { } statement) yield break;
        string code = context.Slice(statement);
        var target = context.Span;
        if (target.Start != statement.Start || context.LastName(target) is not { } field || field.Start - 1 <= target.Start) yield break;
        string owner = context.Text[target.Start..(field.Start - 1)];
        int line = context.Text.LastIndexOf('\n', Math.Max(0, statement.Start - 1)) + 1;
        string gap = context.NewLine + (string.IsNullOrWhiteSpace(context.Text[line..statement.Start]) ? context.Text[line..statement.Start] : "");
        string copy = owner[(owner.LastIndexOf('.') + 1)..];
        copy = copy.All(character => char.IsLetterOrDigit(character) || character == '_') && copy != owner ? copy : "copy";
        yield return new ScriptFix($"change a copy of {copy} and put it back", statement,
            $"var {copy} = {owner};{gap}{copy}{code[(field.Start - 1 - statement.Start)..]}{gap}{owner} = {copy};", IsSure: true);
    }

    private static IEnumerable<ScriptFix> Arguments(FixContext context)
    {
        int from = context.Marked.EndsWith(')') ? context.Span.Start : context.Span.End;
        if (context.ArgumentsAfter(from, out int close) is not { } given || ScriptCompletion.SignaturesAt(context.Symbols, context.Text, close) is not { } known) yield break;
        var overloads = known.Signatures.Select(SignatureText.Parameters).OrderBy(parameters => Math.Abs(parameters.Count - given.Count)).ToList();
        foreach (var parameters in overloads.Take(3))
        {
            if (parameters.Count > given.Count)
            {
                string added = string.Join(", ", parameters.Skip(given.Count).Select(Example));
                yield return new ScriptFix($"add the missing values: {added}", new TextSpan(close, 0), (given.Count > 0 ? ", " : "") + added);
            }
            else if (parameters.Count < given.Count)
            {
                int start = parameters.Count == 0 ? given[0].Start : given[parameters.Count - 1].End;
                yield return new ScriptFix("remove the extra values", new TextSpan(start, close - start), "");
            }
        }
    }

    private static string Example(string parameter)
    {
        string type = parameter.Split(' ')[0];
        return type switch
        {
            "bool" => "false",
            "string" => "\"\"",
            "float" => "0f",
            "int" or "uint" or "long" or "ulong" or "short" or "ushort" or "byte" or "sbyte" or "double" => "0",
            "Vector2" or "Vector3" or "Quaternion" or "Color" => $"new {type}()",
            _ => "null",
        };
    }

    private static IEnumerable<ScriptFix> Supported(FixContext context)
    {
        string message = context.Error.Message, marked = context.Marked;
        if (message.StartsWith("method groups", StringComparison.Ordinal)) yield return new ScriptFix($"call it: {marked}()", new TextSpan(context.Span.End, 0), "()", IsSure: true);
        if (message.StartsWith("post-increment", StringComparison.Ordinal) && marked.Length > 2)
            yield return new ScriptFix($"write {marked[^1]}= 1 instead", new TextSpan(context.Span.End - 2, 2), $" {marked[^1]}= 1", IsSure: true);
        if (message.StartsWith("const locals", StringComparison.Ordinal) && marked.StartsWith("const ", StringComparison.Ordinal))
            yield return new ScriptFix("make it a normal variable", new TextSpan(context.Span.Start, "const ".Length), "", IsSure: true);
        if (message.StartsWith("decimal", StringComparison.Ordinal) && marked == "decimal")
            yield return new ScriptFix("use double instead", context.Span, "double", IsSure: true);
        if (message.StartsWith("in arguments", StringComparison.Ordinal) && context.TokenAt(context.Span.Start) is { Text: "in" } keyword)
            yield return new ScriptFix("pass it without in", Through(context, keyword.End), "", IsSure: true);
        if (message.StartsWith("named arguments", StringComparison.Ordinal) && context.TokensIn(context.Span).FirstOrDefault(token => FixContext.IsMark(token, ":")) is { Text: not null } colon)
            yield return new ScriptFix($"remove the name {context.Slice(new TextSpan(context.Span.Start, colon.Start - context.Span.Start)).TrimEnd()}:", Through(context, colon.End), "");
    }

    private static TextSpan Through(FixContext context, int end)
    {
        while (end < context.Text.Length && char.IsWhiteSpace(context.Text[end])) end++;
        return new TextSpan(context.Span.Start, end - context.Span.Start);
    }
}
