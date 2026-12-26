using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;
using RefKind = CppSpy.Core.Scripting.Syntax.RefKind;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptChanges
{
    public static HashSet<string> Changed(string source, string recovered)
    {
        var before = Bodies(recovered);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, body) in Bodies(source))
            if (!before.TryGetValue(key, out string? old) || old != body) changed.Add(key);
        return changed;
    }

    public static HashSet<string> Unchanged(string source, string recovered)
    {
        var before = Bodies(recovered);
        return Bodies(source).Where(entry => before.TryGetValue(entry.Key, out string? old) && old == entry.Value).Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
    }

    public static string Key(string typeName, string methodName, int parameterCount) => $"{typeName}.{methodName}/{parameterCount}";

    public static string Reduce(string source, string recovered)
    {
        var reduced = source.ToCharArray();
        foreach (var span in Blanked(source, recovered)) Blank(reduced, span);
        return new string(reduced);
    }

    public static (HashSet<int> Changed, HashSet<int> Unchanged) Methods(Il2CppProgram program, string source, string recovered)
    {
        var blanked = Blanked(source, recovered);
        var bound = Binder.Bind(SyntaxTree.Parse(source), new ScriptSymbols(program), new BindOptions());
        var changed = new HashSet<int>();
        var unchanged = new HashSet<int>();
        foreach (var method in bound.Methods)
        {
            if (method.Target is not ExistingMethodTarget target) continue;
            if (blanked.Any(span => method.Span.Start >= span.Start && method.Span.Start < span.Start + span.Length)) unchanged.Add(target.MethodIndex);
            else changed.Add(target.MethodIndex);
        }
        return (changed, unchanged);
    }

    private static List<TextSpan> Blanked(string source, string recovered)
    {
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, member) in Members(recovered)) before[key] = Compact(Slice(recovered, member.Span));
        var blanked = new List<TextSpan>();
        int blankedEnd = -1;
        foreach (var (key, member) in Members(source))
        {
            if (member.Span.Start < blankedEnd) continue;
            if (!before.TryGetValue(key, out string? old) || old != Compact(Slice(source, member.Span))) continue;
            blanked.Add(member.Span);
            blankedEnd = member.Span.Start + member.Span.Length;
        }
        return blanked;
    }

    internal static List<(string Key, MemberDeclaration Member)> Members(string text)
    {
        var root = SyntaxTree.Parse(text).Root;
        var members = new List<(string, MemberDeclaration)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        AddMembers(root.Types, "", text, members, seen);
        foreach (var space in root.Namespaces) AddNamespace(space, "", text, members, seen);
        return members;
    }

    private static void AddNamespace(NamespaceDeclaration space, string prefix, string text, List<(string, MemberDeclaration)> members, Dictionary<string, int> seen)
    {
        string name = prefix + space.Name + ".";
        AddMembers(space.Types, name, text, members, seen);
        foreach (var inner in space.Namespaces) AddNamespace(inner, name, text, members, seen);
    }

    private static void AddMembers(IEnumerable<MemberDeclaration> declarations, string prefix, string text, List<(string, MemberDeclaration)> members, Dictionary<string, int> seen)
    {
        foreach (var member in declarations)
        {
            string key = prefix + MemberKey(member, text);
            int count = seen.GetValueOrDefault(key);
            seen[key] = count + 1;
            members.Add((count == 0 ? key : $"{key}#{count}", member));
            if (member is ClassDeclaration declaration) AddMembers(declaration.Members, key + ".", text, members, seen);
        }
    }

    private static string MemberKey(MemberDeclaration member, string text) => member switch
    {
        TypeDeclaration type => type.Name,
        MethodDeclaration method => $"{method.Name}<{method.TypeParameters.Count}>({Parameters(method.Parameters, text)})",
        ConstructorDeclaration constructor => $"{(constructor.Modifiers.Contains("static") ? ".cctor" : ".ctor")}({Parameters(constructor.Parameters, text)})",
        PropertyDeclaration property => property.Name,
        IndexerDeclaration indexer => $"this[{Parameters(indexer.Parameters, text)}]",
        EventDeclaration declaration => declaration.Name,
        FieldDeclaration field => string.Join(",", field.Variables.Select(variable => variable.Name)),
        _ => member.GetType().Name,
    };

    private static string Parameters(IReadOnlyList<Parameter> parameters, string text) =>
        string.Join(",", parameters.Select(parameter => RefPrefix(parameter.RefKind) + (parameter.Type is { } type ? Compact(Slice(text, type.Span)) : "")));

    private static string RefPrefix(RefKind kind) => kind == RefKind.None ? "" : kind.ToString().ToLowerInvariant() + " ";

    internal static string Slice(string text, TextSpan span) =>
        span.Start >= text.Length ? "" : text.Substring(span.Start, Math.Min(span.Length, text.Length - span.Start));

    private static void Blank(char[] text, TextSpan span)
    {
        int end = Math.Min(span.Start + span.Length, text.Length);
        for (int i = span.Start; i < end; i++)
            if (text[i] is not ('\r' or '\n')) text[i] = ' ';
    }

    private static Dictionary<string, string> Bodies(string text)
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = SyntaxTree.Parse(text).Root;
        Collect(root.Types, text, bodies);
        foreach (var space in root.Namespaces) Collect(space, text, bodies);
        return bodies;
    }

    private static void Collect(NamespaceDeclaration space, string text, Dictionary<string, string> bodies)
    {
        Collect(space.Types, text, bodies);
        foreach (var inner in space.Namespaces) Collect(inner, text, bodies);
    }

    private static void Collect(IEnumerable<TypeDeclaration> types, string text, Dictionary<string, string> bodies)
    {
        foreach (var type in types)
        {
            if (type is not ClassDeclaration declaration) continue;
            foreach (var member in declaration.Members)
            {
                if (member is ClassDeclaration nested) Collect([nested], text, bodies);
                if (member is not MethodDeclaration method) continue;
                string key = Key(declaration.Name, method.Name, method.Parameters.Count);
                string body = method.Body is { } block ? Compact(text.Substring(block.Span.Start, block.Span.Length)) : "";
                bodies.TryAdd(key, body);
            }
        }
    }

    private static string Compact(string text) => new(text.Where(character => !char.IsWhiteSpace(character)).ToArray());
}
