using System.Globalization;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Naming;

public sealed class StableNames
{
    private const int CharsPerInput = 2;
    private const int MaxInputs = 10;

    private static readonly string[] ClassAccess =
        { "Private", "Public", "NPublic", "NPrivate", "NProtected", "NInternal", "NFamAndAssem", "NFamOrAssem" };

    private static readonly string[] MemberAccess =
        { "CompilerControlled", "Private", "FamAndAssem", "Internal", "Protected", "FamOrAssem", "Public" };

    private readonly Il2CppProgram _p;
    private readonly Dictionary<int, string> _types = new();
    private readonly HashSet<int> _typesBusy = new();
    private readonly Dictionary<int, string> _methods = new();
    private readonly Dictionary<int, string> _fields = new();
    private readonly Dictionary<int, string> _properties = new();
    private readonly Dictionary<int, string> _events = new();
    private Dictionary<int, string>? _semantics;
    private Constants? _constants;
    private readonly object _gate = new();
    private bool _namingTypes, _namingMembers;
    private volatile bool _typesNamed, _membersNamed;
    private bool _withMethods;

    public StableNames(Il2CppProgram program) => _p = program;

    public Dictionary<int, string> TypeOverrides { get; } = new();
    public Dictionary<int, string> NamespaceOverrides { get; } = new();
    public Dictionary<int, string> MethodOverrides { get; } = new();
    public Dictionary<int, string> FieldOverrides { get; } = new();
    public Dictionary<int, string> PropertyOverrides { get; } = new();
    public Dictionary<int, string> EventOverrides { get; } = new();

    public bool IsObfuscated(string name) =>
        HasInvalidChars(name, allowCompilerGenerated: true) || (_p.LooksBeeByteObfuscated && BeeByteHeuristics.LooksGarbled(name));

    public string? OverrideNamespace(int typeDef) => NamespaceOverrides.TryGetValue(typeDef, out var clean) ? clean : null;

    public string Type(int typeDef)
    {
        if (typeDef < 0 || typeDef >= _p.Types.Length) return "?";
        if (TypeOverrides.TryGetValue(typeDef, out var clean)) return clean;
        string raw = _p.Types[typeDef].RawName;
        if (!IsObfuscated(raw)) return raw;
        EnsureAllTypes();
        return _types.TryGetValue(typeDef, out var name) ? name : raw;
    }

    public string? OverrideType(int typeDef)
    {
        if (TypeOverrides.TryGetValue(typeDef, out var clean)) return TypeTable.StripArity(clean);
        if (typeDef < 0 || typeDef >= _p.Types.Length || !IsObfuscated(_p.Types[typeDef].RawName)) return null;
        EnsureAllTypes();
        string name = _types.TryGetValue(typeDef, out var stable) ? stable : _p.Types[typeDef].RawName;
        return TypeTable.StripArity(name);
    }

    public string Method(int methodIndex)
    {
        if (MethodOverrides.TryGetValue(methodIndex, out var clean)) return clean;
        string raw = _p.Methods[methodIndex].Name;
        if (!IsObfuscated(raw)) return raw;
        EnsureAllMembers();
        return _methods.TryGetValue(methodIndex, out var name) ? name : raw;
    }

    public string Field(int fieldIndex)
    {
        if (FieldOverrides.TryGetValue(fieldIndex, out var clean)) return clean;
        string raw = _p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex);
        if (!IsObfuscated(raw)) return raw;
        EnsureAllMembers();
        return _fields.TryGetValue(fieldIndex, out var name) ? name : raw;
    }

    public string Property(int propertyIndex)
    {
        if (PropertyOverrides.TryGetValue(propertyIndex, out var clean)) return clean;
        string raw = _p.Meta.GetString(_p.Meta.Properties[propertyIndex].NameIndex);
        if (!IsObfuscated(raw)) return raw;
        EnsureAllMembers();
        return _properties.TryGetValue(propertyIndex, out var name) ? name : raw;
    }

    public string Event(int eventIndex)
    {
        if (EventOverrides.TryGetValue(eventIndex, out var clean)) return clean;
        string raw = _p.Meta.GetString(_p.Meta.Events[eventIndex].NameIndex);
        if (!IsObfuscated(raw)) return raw;
        EnsureAllMembers();
        return _events.TryGetValue(eventIndex, out var name) ? name : raw;
    }

    public string Param(int paramIndex, int position)
    {
        string raw = _p.Meta.GetString(_p.Meta.Parameters[paramIndex].NameIndex);
        return IsObfuscated(raw) ? "param_" + position : raw;
    }

    public string TypeMember(TypeRef? typeRef)
    {
        if (typeRef is null) return "Object";
        string name = typeRef.Code switch
        {
            Et.Ptr => "ptr_" + TypeMember(typeRef.Element),
            Et.ByRef => "byref_" + TypeMember(typeRef.Element),
            Et.SzArray or Et.Array => "ArrayOf" + TypeMember(typeRef.Element),
            Et.GenericInst => DefinitionMember(typeRef.TypeDef) + string.Concat(typeRef.Args.Select(a => "_" + TypeMember(a))),
            Et.Class or Et.ValueType => DefinitionMember(typeRef.TypeDef),
            Et.Var or Et.MVar => GenericParamName(typeRef.GenericParam),
            _ => Primitive(typeRef.Code),
        };
        return typeRef.ByRef && typeRef.Code != Et.ByRef ? "byref_" + name : name;
    }

    private string DefinitionMember(int typeDef) => typeDef < 0 ? "Object" : Type(typeDef).Replace('`', '_');

    private string GenericParamName(int index) =>
        index >= 0 && index < _p.Meta.GenericParams.Length ? _p.Meta.GetString(_p.Meta.GenericParams[index].NameIndex) : "T";

    private static string Primitive(byte code) => code switch
    {
        Et.Void => "Void",
        Et.Boolean => "Boolean",
        Et.Char => "Char",
        Et.I1 => "SByte",
        Et.U1 => "Byte",
        Et.I2 => "Int16",
        Et.U2 => "UInt16",
        Et.I4 => "Int32",
        Et.U4 => "UInt32",
        Et.I8 => "Int64",
        Et.U8 => "UInt64",
        Et.R4 => "Single",
        Et.R8 => "Double",
        Et.String => "String",
        Et.I => "IntPtr",
        Et.U => "UIntPtr",
        Et.TypedByRef => "TypedReference",
        _ => "Object",
    };

    private void EnsureAllTypes()
    {
        if (_typesNamed) return;
        lock (_gate)
        {
            if (_typesNamed || _namingTypes) return;
            _namingTypes = true;
            NameAllTypes();
            _typesNamed = true;
        }
    }

    private void NameAllTypes()
    {
        for (int typeIndex = 0; typeIndex < _p.Types.Length; typeIndex++)
            if (IsObfuscated(_p.Types[typeIndex].RawName)) StableType(typeIndex);

        var shared = _types.GroupBy(pair => pair.Value, StringComparer.Ordinal).Where(group => group.Count() > 1).SelectMany(group => group.Select(pair => pair.Key)).ToList();
        foreach (int typeIndex in shared) _types.Remove(typeIndex);
        _withMethods = true;
        foreach (int typeIndex in shared.Order())
            if (!_types.ContainsKey(typeIndex)) StableType(typeIndex);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in _types.Values) counts[name] = counts.TryGetValue(name, out var previous) ? previous + 1 : 1;

        var renamed = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int currentType = 0; currentType < _p.Types.Length; currentType++)
        {
            if (!_types.TryGetValue(currentType, out var name)) continue;
            string suffix = "";
            int tick = name.LastIndexOf('`');
            if (tick > 0)
            {
                suffix = name.Substring(tick);
                name = name.Substring(0, tick);
            }
            if (counts[_types[currentType]] == 1)
            {
                _types[currentType] = name + "Unique" + suffix;
                continue;
            }
            int occurrence = renamed.TryGetValue(_types[currentType], out var seen) ? seen + 1 : 0;
            renamed[_types[currentType]] = occurrence;
            _types[currentType] = name + occurrence + suffix;
        }
    }

    private void EnsureAllMembers()
    {
        if (_membersNamed) return;
        lock (_gate)
        {
            if (_membersNamed || _namingMembers) return;
            _namingMembers = true;
            EnsureAllTypes();
            for (int typeIndex = 0; typeIndex < _p.Types.Length; typeIndex++) EnsureMembers(typeIndex);
            _membersNamed = true;
        }
    }

    private string StableType(int typeDef)
    {
        if (_types.TryGetValue(typeDef, out var known)) return known;
        if (!_typesBusy.Add(typeDef)) return _p.Types[typeDef].Name;
        string name = BuildType(typeDef);
        _typesBusy.Remove(typeDef);
        _types[typeDef] = name;
        return name;
    }

    private string BuildType(int typeDef)
    {
        int rootTypeDef = typeDef;
        int depth = -1;
        for (int current = typeDef; current >= 0 && depth < 128; current = BaseTypeDef(current))
        {
            rootTypeDef = current;
            depth++;
            if (!IsObfuscated(_p.Types[current].RawName)) break;
        }

        var typeInfo = _p.Types[typeDef];
        uint flags = typeInfo.Def.Flags;
        var builder = new StringBuilder(string.Concat(Parts(ClassRef(rootTypeDef))));
        if (depth > 0) builder.Append(depth);
        if (typeInfo.RawName.StartsWith('<')) builder.Append("CompilerGenerated");
        builder.Append(ClassAccess[(int)(flags & 7)]);
        if ((flags & 0x80) != 0) builder.Append("Abstract");
        if ((flags & 0x100) != 0) builder.Append("Sealed");
        if ((flags & 0x400) != 0) builder.Append("SpecialName");

        foreach (var interfaceRef in InterfaceRefs(typeDef))
            if (interfaceRef.TypeDef >= 0 && !IsObfuscated(_p.Types[interfaceRef.TypeDef].RawName))
                builder.Append(string.Concat(Parts(interfaceRef)));

        var unique = new UniqueNames();
        var fields = _p.TypeFields(typeDef).ToList();
        bool isEnum = typeInfo.IsEnum;
        foreach (int fieldIndex in fields)
        {
            if (!isEnum) PushAll(unique, Parts(FieldType(fieldIndex)));
            unique.Push(_p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex));
            if (unique.Full) break;
        }
        if (isEnum) unique.Push(fields.Count + "v");

        var definition = _p.Meta.Types[typeDef];
        for (int k = 0; k < definition.PropertyCount && !unique.Full; k++)
        {
            int propertyIndex = definition.PropertyStart + k;
            PushAll(unique, Parts(PropertyType(propertyIndex)));
            unique.Push(_p.Meta.GetString(_p.Meta.Properties[propertyIndex].NameIndex));
        }

        if (_p.Types[rootTypeDef].RawName == "MulticastDelegate")
        {
            foreach (int methodIndex in _p.TypeMethods(typeDef))
            {
                if (_p.Methods[methodIndex].Name != "Invoke") continue;
                PushAll(unique, Parts(ReturnType(methodIndex)));
                for (int k = 0; k < _p.Meta.Methods[methodIndex].ParameterCount; k++) PushAll(unique, Parts(ParamType(methodIndex, k)));
                break;
            }
        }

        foreach (int memberMethodIndex in _withMethods || (flags & 0x20) != 0 ? _p.TypeMethods(typeDef) : Enumerable.Empty<int>())
        {
            if (unique.Full) break;
            unique.Push(_p.Methods[memberMethodIndex].Name);
            PushAll(unique, Parts(ReturnType(memberMethodIndex)));
            for (int k = 0; k < _p.Meta.Methods[memberMethodIndex].ParameterCount; k++)
            {
                unique.Push(_p.Meta.GetString(_p.Meta.Parameters[_p.Meta.Methods[memberMethodIndex].ParameterStart + k].NameIndex));
                PushAll(unique, Parts(ParamType(memberMethodIndex, k)));
                if (unique.Full) break;
            }
        }

        builder.Append(unique.Generate());
        if (typeInfo.Arity > 0) builder.Append('`').Append(typeInfo.Arity);
        return builder.ToString();
    }

    private static void PushAll(UniqueNames unique, List<string> parts)
    {
        foreach (var part in parts) unique.Push(part);
    }

    private List<string> Parts(TypeRef? typeRef)
    {
        if (typeRef is null) return new() { "Object" };
        if (typeRef.Code == Et.GenericInst)
        {
            var list = new List<string> { DefinitionPart(typeRef.TypeDef).Split('`')[0], typeRef.Args.Length.ToString() };
            foreach (var arg in typeRef.Args) list.AddRange(Parts(arg));
            return list;
        }
        if ((typeRef.Code == Et.Class || typeRef.Code == Et.ValueType) && typeRef.TypeDef >= 0) return new() { DefinitionPart(typeRef.TypeDef) };
        return new() { TypeMember(typeRef) };
    }

    private string DefinitionPart(int typeDef)
    {
        if (typeDef < 0) return "Object";
        string raw = _p.Types[typeDef].RawName;
        if (!IsObfuscated(raw)) return raw;
        return (StableHash(StableType(typeDef)) % 100).ToString();
    }

    private int BaseTypeDef(int typeDef)
    {
        int parent = _p.Meta.Types[typeDef].ParentIndex;
        if (parent < 0) return -1;
        int baseDef = _p.TypeTable.Get(parent).TypeDef;
        return baseDef >= 0 && baseDef != typeDef ? baseDef : -1;
    }

    private TypeRef ClassRef(int typeDef) => _p.TypeTable.Get(_p.Meta.Types[typeDef].ByvalTypeIndex);

    private IEnumerable<TypeRef> InterfaceRefs(int typeDef)
    {
        var definition = _p.Meta.Types[typeDef];
        for (int k = 0; k < definition.InterfacesCount; k++)
            yield return _p.TypeTable.Get(_p.Meta.Interfaces[definition.InterfacesStart + k]);
    }

    private TypeRef FieldType(int fieldIndex) => _p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex);

    private TypeRef ReturnType(int methodIndex) => _p.TypeTable.Get(_p.Meta.Methods[methodIndex].ReturnType);

    private TypeRef ParamType(int methodIndex, int parameterIndex) =>
        _p.TypeTable.Get(_p.Meta.Parameters[_p.Meta.Methods[methodIndex].ParameterStart + parameterIndex].TypeIndex);

    private TypeRef? PropertyType(int propertyIndex)
    {
        var propertyDefinition = _p.Meta.Properties[propertyIndex];
        if (propertyDefinition.Get >= 0) return ReturnType(propertyDefinition.Get);
        if (propertyDefinition.Set >= 0 && _p.Meta.Methods[propertyDefinition.Set].ParameterCount > 0)
            return ParamType(propertyDefinition.Set, _p.Meta.Methods[propertyDefinition.Set].ParameterCount - 1);
        return null;
    }

    private void EnsureMembers(int typeDef)
    {
        var methods = new List<(int Index, string Name)>();
        foreach (int methodIndex in _p.TypeMethods(typeDef))
            if (IsObfuscated(_p.Methods[methodIndex].Name)) methods.Add((methodIndex, MethodStable(methodIndex)));
        Assign(methods, _methods);

        var fields = new List<(int Index, string Name)>();
        foreach (int fieldIndex in _p.TypeFields(typeDef))
            if (IsObfuscated(_p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex))) fields.Add((fieldIndex, EnumValueName(typeDef, fieldIndex) ?? FieldStable(fieldIndex)));
        Assign(fields, _fields);

        var definition = _p.Meta.Types[typeDef];
        var properties = new List<(int Index, string Name)>();
        for (int k = 0; k < definition.PropertyCount; k++)
        {
            int propertyIndex = definition.PropertyStart + k;
            if (IsObfuscated(_p.Meta.GetString(_p.Meta.Properties[propertyIndex].NameIndex)))
                properties.Add((propertyIndex, "prop_" + TypeMember(PropertyType(propertyIndex))));
        }
        Assign(properties, _properties);

        var events = new List<(int Index, string Name)>();
        for (int k = 0; k < definition.EventCount; k++)
        {
            int eventIndex = definition.EventStart + k;
            if (IsObfuscated(_p.Meta.GetString(_p.Meta.Events[eventIndex].NameIndex)))
                events.Add((eventIndex, "event_" + TypeMember(_p.TypeTable.Get(_p.Meta.Events[eventIndex].TypeIndex))));
        }
        Assign(events, _events);
    }

    private static void Assign(List<(int Index, string Name)> items, Dictionary<int, string> destination)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (index, name) in items)
        {
            int count = seen.TryGetValue(name, out var previous) ? previous + 1 : 1;
            seen[name] = count;
            destination[index] = count > 1 ? name + "_" + count : name;
        }
    }

    private string MethodStable(int methodIndex)
    {
        var definition = _p.Meta.Methods[methodIndex];
        uint attributes = definition.Flags;
        var builder = new StringBuilder("Method_");
        builder.Append(MemberAccess[Math.Min((int)(attributes & 7), MemberAccess.Length - 1)]);
        if ((attributes & 0x400) != 0) builder.Append("_Abstract");
        if ((attributes & 0x40) != 0) builder.Append("_Virtual");
        if ((attributes & 0x10) != 0) builder.Append("_Static");
        if ((attributes & 0x20) != 0) builder.Append("_Final");
        if ((attributes & 0x100) != 0) builder.Append("_New");
        if (Semantics.TryGetValue(methodIndex, out var semantic)) builder.Append(semantic);
        builder.Append('_').Append(TypeMember(ReturnType(methodIndex)));
        for (int k = 0; k < definition.ParameterCount; k++) builder.Append('_').Append(TypeMember(ParamType(methodIndex, k)));
        return builder.ToString();
    }

    private string? EnumValueName(int typeDef, int fieldIndex)
    {
        uint attributes = _p.FieldAttributes(fieldIndex);
        if (!_p.Types[typeDef].IsEnum || (attributes & 0x10) == 0 || (attributes & 0x8000) == 0) return null;
        _constants ??= new Constants(_p);
        if (!_constants.TryFieldDefault(fieldIndex, out var defaultValue)) return null;
        var underlyingType = new TypeRef { Code = _constants.UnderlyingCode(typeDef) };
        return _constants.Read(underlyingType, defaultValue.DataIndex) is { } value ? "EnumValue" + (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Replace("-", "Minus") : null;
    }

    private string FieldStable(int fieldIndex)
    {
        uint attributes = _p.FieldAttributes(fieldIndex);
        var builder = new StringBuilder("field_");
        builder.Append(MemberAccess[Math.Min((int)(attributes & 7), MemberAccess.Length - 1)]);
        if ((attributes & 0x10) != 0) builder.Append("_Static");
        return builder.Append('_').Append(TypeMember(FieldType(fieldIndex))).ToString();
    }

    private Dictionary<int, string> Semantics
    {
        get
        {
            if (_semantics is not null) return _semantics;
            var semantics = new Dictionary<int, string>();
            var meta = _p.Meta;
            foreach (var definition in meta.Types)
            {
                void Mark(int accessor, string suffix) { if (accessor >= 0) semantics[definition.MethodStart + accessor] = suffix; }
                for (int k = 0; k < definition.PropertyCount && definition.PropertyStart + k < meta.Properties.Length; k++)
                {
                    var property = meta.Properties[definition.PropertyStart + k];
                    Mark(property.Get, "_get");
                    Mark(property.Set, "_set");
                }
                for (int k = 0; k < definition.EventCount && definition.EventStart + k < meta.Events.Length; k++)
                {
                    var raised = meta.Events[definition.EventStart + k];
                    Mark(raised.Add, "_add");
                    Mark(raised.Remove, "_rem");
                    Mark(raised.Raise, "_fire");
                }
            }
            _semantics = semantics;
            return _semantics;
        }
    }

    private static bool HasInvalidChars(string text, bool allowCompilerGenerated)
    {
        foreach (char character in text)
        {
            bool valid = character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '`'
                || (allowCompilerGenerated && character is '.' or '<' or '>');
            if (!valid) return true;
        }
        return false;
    }

    private static ulong StableHash(string text)
    {
        ulong hash = 0;
        foreach (char character in text) hash = unchecked(hash * 37 + character);
        return hash;
    }

    private readonly record struct Entry(string Key, float Weight);

    private sealed class UniqueNames
    {
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
        private readonly SortedSet<Entry> _entries = new(Comparer<Entry>.Create((a, b) => a.Weight.CompareTo(b.Weight)));

        public bool Full => _counts.Count >= MaxInputs;

        public void Push(string input)
        {
            if (HasInvalidChars(input, allowCompilerGenerated: false)) return;
            string key = input.Substring(0, Math.Min(input.Length, CharsPerInput));
            int seen = _counts.TryGetValue(key, out var previous) ? previous : 0;
            _counts[key] = seen + 1;
            float order = _entries.Count / 100f;
            float weight = _counts.Count + (seen + 1) * 2 + order;
            _entries.Add(new Entry(key, weight));
        }

        public string Generate() => string.Concat(_entries.Take(MaxInputs).Select(e => e.Key));
    }
}
