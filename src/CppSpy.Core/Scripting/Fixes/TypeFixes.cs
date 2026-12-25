using System.Text.RegularExpressions;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Fixes;

internal static class TypeFixes
{
    private static readonly Regex Convert = new(@"^(argument (?<index>\d+): )?cannot convert from (?<from>.+) to (?<to>.+)$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Numbers = new(StringComparer.Ordinal) { "sbyte", "byte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "char" };
    private static readonly Regex Simple = new(@"^[\w.]+(\([^()]*\))?$|^""[^""]*""$", RegexOptions.CultureInvariant);

    public static IEnumerable<ScriptFix> For(FixContext context)
    {
        if (Reals(context, context.Span) is { } reals)
        {
            yield return reals;
            if (IsLiteral(context, context.Span)) yield break;
        }
        if (Convert.Match(context.Error.Message) is not { Success: true } match) yield break;
        var value = context.Span;
        if (match.Groups["index"] is { Success: true } index)
        {
            var arguments = context.ArgumentsAfter(NameEnd(context), out _);
            int position = int.Parse(index.Value) - 1;
            if (arguments is null || position >= arguments.Count) yield break;
            value = arguments[position];
            if (Reals(context, value) is { } real)
            {
                yield return real;
                if (IsLiteral(context, value)) yield break;
            }
        }
        string from = match.Groups["from"].Value, to = match.Groups["to"].Value, text = context.Slice(value), wrapped = Simple.IsMatch(text) ? text : $"({text})";
        string shown = Short(to);
        ScriptFix Replace(string title, string code, bool sure = false) => new(title, value, code, sure);
        if (context.TokensIn(value).FirstOrDefault(token => FixContext.IsMark(token, "=")) is { Text: not null } assign)
            yield return new ScriptFix("use == to compare", new TextSpan(assign.Start, 1), "==", IsSure: true);
        if (to == "bool" && context.TokenBefore(value.Start) is { } not && FixContext.IsMark(not, "!"))
        {
            var whole = new TextSpan(not.Start, value.End - not.Start);
            yield return new ScriptFix("check that it is empty: == null", whole, $"{wrapped} == null");
            yield return new ScriptFix("check that it is 0: == 0", whole, $"{wrapped} == 0");
        }
        else if (to == "bool")
        {
            yield return Replace("check that it is not empty: != null", $"{wrapped} != null");
            yield return Replace("check that it is not 0: != 0", $"{wrapped} != 0");
        }
        if (Short(to) is "string" or "String")
        {
            yield return Replace("turn it into text", $"{wrapped}.ToString()", sure: true);
            yield return Replace("turn it into text", $"\"\" + {wrapped}", sure: true);
        }
        if (to == "int") yield return Replace("round it: Mathf.RoundToInt", $"Mathf.RoundToInt({text})");
        if (Short(from) is "string" or "String") yield return Replace($"read the {shown} from the text", $"{shown}.Parse({text})");
        if (shown == "GameObject") yield return Replace("use its gameObject", $"{wrapped}.gameObject", sure: true);
        if (shown == "Transform") yield return Replace("use its transform", $"{wrapped}.transform", sure: true);
        if (shown == "Vector3") yield return Replace("use its position", Short(from) == "Transform" ? $"{wrapped}.position" : $"{wrapped}.transform.position");
        if (IsComponent(context, to)) yield return Replace($"get the {shown} on it", $"{wrapped}.GetComponent<{shown}>()");
        if (Numbers.Contains(from) ? Numbers.Contains(to) || TypeOf(context, to) is { IsEnum: true } : TypeOf(context, to) is { IsValueType: false }) yield return Replace($"treat it as {shown}", $"({shown}){wrapped}");
    }

    private static bool IsLiteral(FixContext context, TextSpan span) => context.TokensIn(span).Count() == 1;

    private static TypeInfo? TypeOf(FixContext context, string name) =>
        context.Symbols.Program.Types.FirstOrDefault(type => type.Name == Short(name) && (!name.Contains('.') || context.Symbols.Program.TypeName(type.Index) == name));

    private static bool IsComponent(FixContext context, string name) =>
        TypeOf(context, name) is { } type && context.Symbols.ByvalType(type.Index) is { } reference
        && context.Symbols.Hierarchy(reference).Any(owner => owner.TypeDef >= 0 && context.Symbols.Program.TypeName(owner.TypeDef) == "UnityEngine.Component");

    private static int NameEnd(FixContext context) => context.Marked.EndsWith(')') ? context.Span.Start : context.Span.End;

    private static ScriptFix? Reals(FixContext context, TextSpan span)
    {
        var literals = context.TokensIn(span).Where(token => token.Kind == TokenKind.Real && token.Suffix.Length == 0).ToList();
        if (literals.Count == 0) return null;
        string text = context.Slice(span);
        for (int i = literals.Count - 1; i >= 0; i--) text = text.Insert(literals[i].End - span.Start, "f");
        return new ScriptFix(literals.Count == 1 ? $"add an f: {context.Slice(new TextSpan(literals[0].Start, literals[0].End - literals[0].Start))}f" : "add an f to the numbers", span, text, IsSure: true) { CanReveal = true };
    }

    private static string Short(string type) => type.Contains('<') ? type : type[(type.LastIndexOf('.') + 1)..];
}
