using CppSpy.Core.Scripting.Syntax;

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
