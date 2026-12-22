using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    private const int StaticMember = 0x10;
    private static readonly string[] HiddenPrefixes = { "get_", "set_", "add_", "remove_", "op_" };

    internal IEnumerable<CompletionItem> MembersOf(TypeRef type, bool? isStatic)
    {
        foreach (var owner in Hierarchy(type))
        {
            if (owner.TypeDef < 0 || owner.TypeDef >= Program.Meta.Types.Length) continue;
            foreach (var item in FieldItems(owner.TypeDef, isStatic)) yield return item;
            foreach (var item in PropertyItems(owner.TypeDef, isStatic)) yield return item;
            foreach (int method in MethodIndicesOf(owner.TypeDef))
                if (IsTyped(Program.Methods[method].Name) && Matches(Program.Methods[method].Def.Flags, isStatic)) yield return MethodItem(method, Program.Methods[method].Name);
        }
    }

    internal IEnumerable<CompletionItem> ConstructorItems(int typeDef, string name) =>
        MethodIndicesOf(typeDef).Where(method => Program.Methods[method].Name == ".ctor").Select(method => MethodItem(method, name) with { Detail = $"{name}({ParametersOf(method)})" });

    internal IEnumerable<CompletionItem> NestedTypeItems(int typeDef) =>
        Program.Types[typeDef].Nested.Where(nested => IsTyped(Program.Types[nested].Name)).Select(TypeItem);

    internal IEnumerable<CompletionItem> TypeItemsIn(IReadOnlySet<string> namespaces)
    {
        for (int t = 0; t < Program.Types.Length; t++)
            if (Program.Types[t].DeclaringIndex < 0 && namespaces.Contains(Program.Types[t].Namespace) && IsTyped(Program.Types[t].Name)) yield return TypeItem(t);
    }

    internal IEnumerable<CompletionItem> NamespaceItems(string parent)
    {
        string prefix = parent.Length == 0 ? "" : parent + ".";
        return Program.Types.Select(type => type.Namespace).Distinct(StringComparer.Ordinal)
            .Where(ns => ns.Length > prefix.Length && ns.StartsWith(prefix, StringComparison.Ordinal))
            .Select(ns => ns[prefix.Length..].Split('.')[0]).Distinct(StringComparer.Ordinal)
            .Where(IsTyped).Select(name => new CompletionItem(name, CompletionKind.Namespace, "namespace " + prefix + name));
    }

    private IEnumerable<CompletionItem> FieldItems(int typeDef, bool? isStatic)
    {
        var definition = Program.Meta.Types[typeDef];
        for (int k = 0; k < definition.FieldCount; k++)
        {
            int field = definition.FieldStart + k;
            string name = Program.Meta.GetString(Program.Meta.Fields[field].NameIndex);
            if (IsTyped(name) && Matches(Program.FieldAttributes(field), isStatic))
                yield return new CompletionItem(name, CompletionKind.Field, $"{Program.TypeTable.Name(Program.Meta.Fields[field].TypeIndex)} {name}");
        }
    }

    private IEnumerable<CompletionItem> PropertyItems(int typeDef, bool? isStatic)
    {
        var definition = Program.Meta.Types[typeDef];
        for (int k = 0; k < definition.PropertyCount; k++)
        {
            int index = definition.PropertyStart + k;
            if (index < 0 || index >= Program.Meta.Properties.Length) break;
            var property = Program.Meta.Properties[index];
            string name = Program.Meta.GetString(property.NameIndex);
            if (!IsTyped(name) || AccessorOf(definition, property) is not { } accessor || !Matches(accessor.Flags, isStatic)) continue;
            int type = property.Get >= 0 ? accessor.ReturnType : Program.Meta.Parameters[accessor.ParameterStart].TypeIndex;
            string accessors = (property.Get >= 0 ? "get; " : "") + (property.Set >= 0 ? "set; " : "");
            yield return new CompletionItem(name, CompletionKind.Property, $"{Program.TypeTable.Name(type)} {name} {{ {accessors}}}");
        }
    }

    private MethodDef? AccessorOf(TypeDef definition, PropertyDef property)
    {
        int accessor = property.Get >= 0 ? property.Get : property.Set;
        int method = definition.MethodStart + accessor;
        if (accessor < 0 || method >= Program.Methods.Length) return null;
        var found = Program.Methods[method].Def;
        return found.ParameterCount == (property.Get >= 0 ? 0 : 1) ? found : null;
    }

    private CompletionItem MethodItem(int method, string name)
    {
        var info = Program.Methods[method];
        var generics = Program.MethodGenericParams(info);
        string suffix = generics.Count > 0 ? $"<{string.Join(", ", generics)}>" : "";
        return new CompletionItem(name, CompletionKind.Method, $"{Program.TypeTable.Name(info.Def.ReturnType)} {name}{suffix}({ParametersOf(method)})");
    }

    private string ParametersOf(int method)
    {
        var definition = Program.Methods[method].Def;
        return string.Join(", ", Enumerable.Range(definition.ParameterStart, definition.ParameterCount)
            .Select(index => Program.Meta.Parameters[index])
            .Select(parameter => $"{Program.TypeTable.Name(parameter.TypeIndex)} {Program.Meta.GetString(parameter.NameIndex)}"));
    }

    private CompletionItem TypeItem(int typeDef)
    {
        var type = Program.Types[typeDef];
        string kind = type.IsEnum ? "enum" : type.IsInterface ? "interface" : type.IsValueType ? "struct" : "class";
        return new CompletionItem(type.Name, CompletionKind.Type, $"{kind} {Program.TypeName(typeDef)}");
    }

    private static bool Matches(uint attributes, bool? isStatic) => isStatic is not { } wanted || (attributes & StaticMember) != 0 == wanted;

    private static bool IsTyped(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(character => char.IsLetterOrDigit(character) || character == '_')
        && !HiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
}
