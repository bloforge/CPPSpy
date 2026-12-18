using CppSpy.Core.Naming;

namespace CppSpy.Core.Il2Cpp;

public sealed record FieldNameSuggestion(int Field, string Key, string Owner, string Current, string Suggested);

public static class FieldNameSuggestions
{
    public static IReadOnlyList<FieldNameSuggestion> Suggest(Il2CppProgram program)
    {
        var slots = new List<FieldNameSuggester.Slot>();
        for (int typeDef = 0; typeDef < program.Types.Length; typeDef++)
        {
            foreach (int field in program.TypeFields(typeDef))
            {
                string raw = program.Meta.GetString(program.Meta.Fields[field].NameIndex);
                slots.Add(new FieldNameSuggester.Slot(field, typeDef, raw, ReadableType(program, field), program.Names.IsObfuscated(raw)));
            }
        }
        var byField = slots.ToDictionary(slot => slot.Index);
        return FieldNameSuggester.Suggest(slots)
            .Select(suggestion => Describe(program, byField[suggestion.Index].Owner, suggestion.Index, suggestion.Name))
            .ToList();
    }

    public static void Reapply(Il2CppProgram program, IReadOnlyDictionary<string, string> edits)
    {
        if (edits.Count == 0) return;
        for (int typeDef = 0; typeDef < program.Types.Length; typeDef++)
        {
            foreach (int field in program.TypeFields(typeDef))
            {
                if (edits.TryGetValue(Key(program, typeDef, field), out string? name)) program.Names.FieldOverrides[field] = name;
            }
        }
    }

    public static string Key(Il2CppProgram program, int owner, int field)
    {
        var definition = program.Meta.Types[owner];
        string name = program.Types[owner].RawName;
        string namespaceName = program.Meta.GetString(definition.NamespaceIndex);
        string typeName = namespaceName.Length > 0 ? namespaceName + "." + name : name;
        return typeName + "::" + program.Meta.GetString(program.Meta.Fields[field].NameIndex);
    }

    private static FieldNameSuggestion Describe(Il2CppProgram program, int owner, int field, string suggested) =>
        new(field, Key(program, owner, field), program.TypeName(owner), program.Names.Field(field), suggested);

    private static string? ReadableType(Il2CppProgram program, int field)
    {
        int typeIndex = program.Meta.Fields[field].TypeIndex;
        if (typeIndex < 0 || typeIndex >= program.TypeTable.Count) return null;
        var type = program.TypeTable.Get(typeIndex);
        if (type.Code is not (Et.Class or Et.ValueType) || type.TypeDef < 0 || type.TypeDef >= program.Types.Length) return null;
        string raw = program.Types[type.TypeDef].RawName;
        return program.Names.IsObfuscated(raw) ? null : raw;
    }
}
