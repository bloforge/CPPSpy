namespace CppSpy.Core.Il2Cpp;

public sealed class HookKeys
{
    private readonly Il2CppProgram _p;
    private Dictionary<string, int>? _methods;
    private Dictionary<string, int>? _fields;
    private Dictionary<string, (int TypeDef, int Property)>? _properties;
    private Dictionary<string, int>? _types;
    private Dictionary<string, int>? _literals;

    public HookKeys(Il2CppProgram program) => _p = program;

    public string Method(MethodInfo method)
    {
        var parameters = Enumerable.Range(method.Def.ParameterStart, method.Def.ParameterCount)
            .Select(index => index >= 0 && index < _p.Meta.Parameters.Length ? _p.TypeTable.Name(_p.Meta.Parameters[index].TypeIndex, full: true) : "?");
        return $"{_p.TypeName(method.TypeIndex)}::{method.Name}({string.Join(",", parameters)})";
    }

    public string Field(int fieldIndex) => $"{_p.TypeName(_p.Index.FieldOwner(fieldIndex))}::{_p.FieldDisplayName(fieldIndex)}";

    public string Property(int typeDef, int property) => $"{_p.TypeName(typeDef)}::{_p.Meta.GetString(_p.Meta.Properties[property].NameIndex)}";

    public string Type(int typeDef) => _p.TypeName(typeDef);

    public string Literal(int index) => _p.Meta.OriginalStringLiteral(index);

    public int? FindMethod(string key)
    {
        if (_methods is null)
        {
            _methods = new(StringComparer.Ordinal);
            foreach (var method in _p.Methods) _methods.TryAdd(Method(method), method.Index);
        }
        return _methods.TryGetValue(key, out int index) ? index : null;
    }

    public int? FindField(string key)
    {
        if (_fields is null)
        {
            _fields = new(StringComparer.Ordinal);
            for (int typeDef = 0; typeDef < _p.Types.Length; typeDef++)
                foreach (int field in _p.TypeFields(typeDef)) _fields.TryAdd($"{_p.TypeName(typeDef)}::{_p.FieldDisplayName(field)}", field);
        }
        return _fields.TryGetValue(key, out int index) ? index : null;
    }

    public (int TypeDef, int Property)? FindProperty(string key)
    {
        if (_properties is null)
        {
            _properties = new(StringComparer.Ordinal);
            for (int typeDef = 0; typeDef < _p.Types.Length; typeDef++)
            {
                var definition = _p.Meta.Types[typeDef];
                for (int k = 0; k < definition.PropertyCount; k++)
                {
                    int property = definition.PropertyStart + k;
                    if (property >= 0 && property < _p.Meta.Properties.Length) _properties.TryAdd(Property(typeDef, property), (typeDef, property));
                }
            }
        }
        return _properties.TryGetValue(key, out var found) ? found : null;
    }

    public int? FindType(string key)
    {
        if (_types is null)
        {
            _types = new(StringComparer.Ordinal);
            for (int typeDef = 0; typeDef < _p.Types.Length; typeDef++) _types.TryAdd(Type(typeDef), typeDef);
        }
        return _types.TryGetValue(key, out int index) ? index : null;
    }

    public int? FindLiteral(string text)
    {
        if (_literals is null)
        {
            _literals = new(StringComparer.Ordinal);
            for (int index = 0; index < _p.Meta.StringLiterals.Length; index++) _literals.TryAdd(Literal(index), index);
        }
        return _literals.TryGetValue(text, out int found) ? found : null;
    }
}
