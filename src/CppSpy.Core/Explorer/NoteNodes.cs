using System.Globalization;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Explorer;

public static class NoteNodes
{
    public static IReadOnlyList<ExplorerNode> TypesWithGroup(Il2CppProgram program, IReadOnlyDictionary<string, string> notes)
    {
        var roots = ExplorerBuilder.Types(program).ToList();
        if (Group(program, notes) is { } group) roots.Insert(0, group);
        return roots;
    }

    private static ExplorerNode? Group(Il2CppProgram program, IReadOnlyDictionary<string, string> notes)
    {
        var nodes = Items(program, notes);
        if (nodes.Count == 0) return null;
        return new ExplorerNode
        {
            Kind = NodeKind.Group,
            Title = "Notes",
            Detail = nodes.Count.ToString("N0", CultureInfo.InvariantCulture),
            Count = nodes.Count,
            Expanded = true,
            Loader = () => nodes,
        };
    }

    public static IReadOnlyList<ExplorerNode> Search(Il2CppProgram program, IReadOnlyDictionary<string, string> notes, string query) =>
        Items(program, Matching(notes, query.Trim()));

    internal static Dictionary<string, string> Matching(IReadOnlyDictionary<string, string> notes, string query)
    {
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        if (query.Length == 0) return matches;
        foreach (var (key, text) in notes)
            if (key.Contains(query, StringComparison.OrdinalIgnoreCase) || text.Contains(query, StringComparison.OrdinalIgnoreCase)) matches[key] = text;
        return matches;
    }

    private static IReadOnlyList<ExplorerNode> Items(Il2CppProgram program, IReadOnlyDictionary<string, string> notes)
    {
        var keys = new HookKeys(program);
        var list = new List<ExplorerNode>();
        foreach (var (key, text) in notes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            if (Node(program, keys, key, text) is { } node) list.Add(node);
        return list;
    }

    private static ExplorerNode? Node(Il2CppProgram program, HookKeys keys, string key, string text)
    {
        if (Resolve(program, keys, key) is not { } target) return null;
        return new ExplorerNode
        {
            Kind = target.Kind,
            Title = key,
            Detail = text.ReplaceLineEndings(" "),
            Tag = target.Tag,
        };
    }

    private static (NodeKind Kind, object Tag)? Resolve(Il2CppProgram program, HookKeys keys, string key)
    {
        if (NoteKey.IsMethod(key))
            return keys.FindMethod(key) is { } method ? (NodeKind.Method, new MethodTag(method)) : null;
        if (NoteKey.IsMember(key))
        {
            if (keys.FindField(key) is { } field) return (NodeKind.Field, new FieldTag(field));
            return keys.FindProperty(key) is { } property && RepresentativeMethod(program, property.TypeDef, property.Property) is { } accessor
                ? (NodeKind.Property, new PropertyTag(property.Property, property.TypeDef, accessor))
                : null;
        }
        return keys.FindType(key) is { } typeDef ? (NodeKind.Class, new TypeTag(typeDef)) : null;
    }

    private static int? RepresentativeMethod(Il2CppProgram program, int typeDef, int property)
    {
        var definition = program.Meta.Types[typeDef];
        var propertyDefinition = program.Meta.Properties[property];
        if (propertyDefinition.Get >= 0) return definition.MethodStart + propertyDefinition.Get;
        return propertyDefinition.Set >= 0 ? definition.MethodStart + propertyDefinition.Set : null;
    }
}
