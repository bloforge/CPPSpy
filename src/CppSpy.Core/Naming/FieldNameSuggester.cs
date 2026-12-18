namespace CppSpy.Core.Naming;

internal static class FieldNameSuggester
{
    internal sealed record Slot(int Index, int Owner, string Raw, string? TypeName, bool Obfuscated);

    internal static IReadOnlyList<(int Index, string Name)> Suggest(IReadOnlyList<Slot> fields)
    {
        var result = new List<(int Index, string Name)>();
        foreach (var owner in fields.GroupBy(field => field.Owner))
        {
            var used = new HashSet<string>(owner.Where(field => !field.Obfuscated).Select(field => field.Raw), StringComparer.Ordinal);
            foreach (var field in owner.Where(field => field.Obfuscated))
            {
                if (CamelCase(field.TypeName) is not { } stem) continue;
                string name = stem;
                for (int suffix = 2; used.Contains(name); suffix++) name = stem + suffix;
                used.Add(name);
                result.Add((field.Index, name));
            }
        }
        return result;
    }

    internal static string? CamelCase(string? typeName)
    {
        if (typeName is null) return null;
        int cut = typeName.LastIndexOfAny(new[] { '.', '/' });
        string simple = cut >= 0 ? typeName[(cut + 1)..] : typeName;
        int arity = simple.IndexOf('`');
        if (arity >= 0) simple = simple[..arity];
        if (simple.Length == 0 || !char.IsLetter(simple[0]) && simple[0] != '_') return null;
        if (!simple.All(c => char.IsLetterOrDigit(c) || c == '_')) return null;
        if (simple.StartsWith("__", StringComparison.Ordinal)) return null;
        return char.ToLowerInvariant(simple[0]) + simple[1..];
    }
}
