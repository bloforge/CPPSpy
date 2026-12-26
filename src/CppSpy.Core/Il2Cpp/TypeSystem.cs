using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class Et
{
    public const byte Void = 1, Boolean = 2, Char = 3, I1 = 4, U1 = 5, I2 = 6, U2 = 7, I4 = 8, U4 = 9, I8 = 0xA, U8 = 0xB,
        R4 = 0xC, R8 = 0xD, String = 0xE, Ptr = 0xF, ByRef = 0x10, ValueType = 0x11, Class = 0x12, Var = 0x13, Array = 0x14,
        GenericInst = 0x15, TypedByRef = 0x16, I = 0x18, U = 0x19, FnPtr = 0x1B, Object = 0x1C, SzArray = 0x1D, MVar = 0x1E,
        Enum = 0x55;
}

public sealed class TypeRef
{
    public byte Code { get; init; }
    public bool ByRef { get; init; }
    public bool Pinned { get; init; }

    public int TypeDef { get; init; } = -1;

    public TypeRef? Element { get; init; }

    public TypeRef[] Args { get; init; } = Array.Empty<TypeRef>();

    public int GenericParam { get; init; } = -1;
    public int Rank { get; init; } = 1;

    public bool IsValueType => Code == Et.ValueType || (Code == Et.GenericInst && GenericDefIsValueType);
    internal bool GenericDefIsValueType { get; set; }

    public bool IsPrimitive => Code is >= Et.Boolean and <= Et.R8 or Et.I or Et.U;

    public bool HasAnyGenericParameters => Code is Et.Var or Et.MVar || Element?.HasAnyGenericParameters == true || Args.Any(arg => arg.HasAnyGenericParameters);
}

public sealed class TypeTable
{
    private readonly PtrReader _rd;
    private readonly Il2CppRegistration _reg;
    private readonly Il2CppMetadata _md;
    private readonly TypeRef?[] _cache;
    private readonly bool[] _busy;

    public TypeTable(PtrReader reader, Il2CppRegistration registration, Il2CppMetadata metadata)
    {
        _rd = reader;
        _reg = registration;
        _md = metadata;
        _cache = new TypeRef?[Math.Max(registration.TypesCount, 0)];
        _busy = new bool[_cache.Length];
    }

    public int Count => _cache.Length;

    public Func<int, string?>? DisplayOverride { get; set; }

    public Func<int, string?>? NamespaceOverride { get; set; }

    private int _stringDef = -2, _objectDef = -2;

    private int FindSystemType(string name)
    {
        for (int i = 0; i < _md.Types.Length; i++)
        {
            var definition = _md.Types[i];
            if (_md.GetString(definition.NameIndex) == name && _md.GetString(definition.NamespaceIndex) == "System") return i;
        }
        return -1;
    }

    public int StringDef => _stringDef != -2 ? _stringDef : _stringDef = FindSystemType("String");

    public int ObjectDef => _objectDef != -2 ? _objectDef : _objectDef = FindSystemType("Object");

    private static readonly TypeRef Unknown = new() { Code = 0 };

    public TypeRef Get(int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= _cache.Length) return Unknown;
        if (_cache[typeIndex] is { } hit) return hit;
        lock (_cache) return GetLocked(typeIndex);
    }

    private TypeRef GetLocked(int typeIndex)
    {
        if (_cache[typeIndex] is { } hit) return hit;
        if (_busy[typeIndex]) return Unknown;
        _busy[typeIndex] = true;
        try
        {
            ulong typePointer = _rd.Ptr(_reg.Types + (ulong)typeIndex * 8);
            return _cache[typeIndex] = Decode(typePointer);
        }
        catch (ArgumentOutOfRangeException) { return Unknown; }
        finally { _busy[typeIndex] = false; }
    }

    private const int MaxDepth = 32, MaxArgs = 255;

    public TypeRef Decode(ulong typePointer) => Decode(typePointer, 0);

    public TypeRef[] InstArgs(ulong inst) => InstArgs(inst, 0);

    private TypeRef[] InstArgs(ulong inst, int depth)
    {
        if (!_rd.IsMapped(inst, 16)) return Array.Empty<TypeRef>();
        uint argc = _rd.U32(inst);
        ulong argv = _rd.Ptr(inst + 8);
        if (argc == 0 || argc > MaxArgs || !_rd.IsMapped(argv, (int)argc * 8)) return Array.Empty<TypeRef>();
        var args = new TypeRef[argc];
        for (uint i = 0; i < argc; i++) args[i] = Decode(_rd.Ptr(argv + i * 8), depth + 1);
        return args;
    }

    private TypeRef Decode(ulong typePointer, int depth)
    {
        if (depth > MaxDepth || !_rd.IsMapped(typePointer, 12)) return Unknown;
        ulong data = _rd.Ptr(typePointer);
        uint bits = _rd.U32(typePointer + 8);
        byte code = (byte)((bits >> 16) & 0xFF);
        int byrefBit = _md.Version < 27 ? 30 : 29;
        bool byref = ((bits >> byrefBit) & 1) != 0, pinned = ((bits >> (byrefBit + 1)) & 1) != 0;

        switch (code)
        {
            case Et.Class or Et.ValueType:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, TypeDef = (int)data };
            case Et.GenericInst:
                {
                    if (!_rd.IsMapped(data, 16)) return Unknown;
                    var definition = _md.Version < 27 ? LegacyGenericDefinition(_rd.U64(data)) : Decode(_rd.Ptr(data), depth + 1);
                    var args = InstArgs(_rd.Ptr(data + 8), depth);
                    return new TypeRef
                    {
                        Code = code,
                        ByRef = byref,
                        Pinned = pinned,
                        TypeDef = definition.TypeDef,
                        Args = args,
                        GenericDefIsValueType = definition.Code == Et.ValueType,
                    };
                }
            case Et.SzArray or Et.Ptr:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, Element = Decode(data, depth + 1) };
            case Et.Array:
                {
                    if (!_rd.IsMapped(data, 9)) return Unknown;
                    var element = Decode(_rd.Ptr(data), depth + 1);
                    return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, Element = element, Rank = Math.Max(1, (int)_rd.U8(data + 8)) };
                }
            case Et.Var or Et.MVar:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, GenericParam = (int)data };
            case Et.String:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, TypeDef = StringDef };
            case Et.Object:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned, TypeDef = ObjectDef };
            default:
                return new TypeRef { Code = code, ByRef = byref, Pinned = pinned };
        }
    }

    private TypeRef LegacyGenericDefinition(ulong typeDefIndex)
    {
        if (typeDefIndex >= (ulong)_md.Types.Length) return Unknown;
        int index = (int)typeDefIndex;
        return new TypeRef { Code = _md.Types[index].IsValueType ? Et.ValueType : Et.Class, TypeDef = index };
    }

    private static string? Keyword(byte code) => code switch
    {
        Et.Void => "void",
        Et.Boolean => "bool",
        Et.Char => "char",
        Et.I1 => "sbyte",
        Et.U1 => "byte",
        Et.I2 => "short",
        Et.U2 => "ushort",
        Et.I4 => "int",
        Et.U4 => "uint",
        Et.I8 => "long",
        Et.U8 => "ulong",
        Et.R4 => "float",
        Et.R8 => "double",
        Et.String => "string",
        Et.Object => "object",
        Et.I => "IntPtr",
        Et.U => "UIntPtr",
        Et.TypedByRef => "TypedReference",
        _ => null,
    };

    public string Name(int typeIndex, bool full = false) => Name(Get(typeIndex), full);

    public string Name(TypeRef type, bool full = false)
    {
        string text = BareName(type, full);
        return type.ByRef ? "ref " + text : text;
    }

    public string BareName(TypeRef type, bool full = false)
    {
        if (Keyword(type.Code) is { } kw) return kw;
        switch (type.Code)
        {
            case Et.Class or Et.ValueType:
                return type.TypeDef >= 0 && type.TypeDef < _md.Types.Length ? DefinitionName(type.TypeDef, full, withGenericParams: true) : "?";
            case Et.GenericInst:
                return type.TypeDef >= 0 && type.TypeDef < _md.Types.Length ? InstanceName(type.TypeDef, type.Args, full) : "?";
            case Et.SzArray: return BareName(type.Element!, full) + "[]";
            case Et.Array: return BareName(type.Element!, full) + "[" + new string(',', type.Rank - 1) + "]";
            case Et.Ptr: return BareName(type.Element!, full) + "*";
            case Et.Var or Et.MVar:
                return type.GenericParam >= 0 && type.GenericParam < _md.GenericParams.Length ? _md.GetString(_md.GenericParams[type.GenericParam].NameIndex) : "T";
            case Et.FnPtr: return "delegate*";
            default: return "?";
        }
    }

    public readonly record struct Level(int TypeDef, string Name, int ParamStart, int OwnCount);

    private Level[]?[]? _chains;

    public IReadOnlyList<Level> Chain(int typeDef)
    {
        if (typeDef < 0 || typeDef >= _md.Types.Length) return BuildChain(typeDef);
        var chains = _chains ??= new Level[]?[_md.Types.Length];
        return chains[typeDef] ??= BuildChain(typeDef).ToArray();
    }

    private List<Level> BuildChain(int typeDef)
    {
        var chain = new List<Level>();
        int cur = typeDef, guard = 0;
        var stack = new Stack<int>();
        while (cur >= 0 && guard++ < 16) { stack.Push(cur); cur = Declaring(cur); }
        int parentArgc = 0;
        while (stack.Count > 0)
        {
            int typeIndex = stack.Pop();
            var definition = _md.Types[typeIndex];
            int argc = 0, start = 0;
            if (definition.GenericContainerIndex >= 0 && definition.GenericContainerIndex < _md.GenericContainers.Length)
            {
                var container = _md.GenericContainers[definition.GenericContainerIndex];
                argc = container.TypeArgc;
                start = container.GenericParameterStart;
            }
            int own = Math.Max(0, argc - parentArgc);
            chain.Add(new Level(typeIndex, StripArity(_md.GetString(definition.NameIndex)), start + (argc - own), own));
            parentArgc = argc;
        }
        return chain;
    }

    private string InstanceName(int typeDef, TypeRef[] args, bool full)
    {
        var chain = Chain(typeDef);
        var builder = new StringBuilder();
        if (full && RootNamespace(chain[0].TypeDef) is { Length: > 0 } ns) builder.Append(ns).Append('.');
        int used = 0;
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) builder.Append('.');
            builder.Append(DisplayOverride?.Invoke(chain[i].TypeDef) ?? chain[i].Name);
            if (chain[i].OwnCount > 0)
            {
                builder.Append('<');
                for (int k = 0; k < chain[i].OwnCount; k++)
                {
                    if (k > 0) builder.Append(", ");
                    builder.Append(used < args.Length ? Name(args[used], full) : "?");
                    used++;
                }
                builder.Append('>');
            }
        }
        return builder.ToString();
    }

    public string DefinitionName(int typeDef, bool full, bool withGenericParams)
    {
        var chain = Chain(typeDef);
        if (chain.Count == 1 && (!withGenericParams || chain[0].OwnCount == 0))
        {
            string name = DisplayOverride?.Invoke(chain[0].TypeDef) ?? chain[0].Name;
            return full && RootNamespace(chain[0].TypeDef) is { Length: > 0 } root ? root + "." + name : name;
        }
        var builder = new StringBuilder();
        if (full && RootNamespace(chain[0].TypeDef) is { Length: > 0 } ns) builder.Append(ns).Append('.');
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) builder.Append('.');
            builder.Append(DisplayOverride?.Invoke(chain[i].TypeDef) ?? chain[i].Name);
            if (withGenericParams && chain[i].OwnCount > 0)
            {
                builder.Append('<');
                for (int k = 0; k < chain[i].OwnCount; k++)
                {
                    if (k > 0) builder.Append(", ");
                    int gp = chain[i].ParamStart + k;
                    builder.Append(gp >= 0 && gp < _md.GenericParams.Length ? _md.GetString(_md.GenericParams[gp].NameIndex) : "T");
                }
                builder.Append('>');
            }
        }
        return builder.ToString();
    }

    private string RootNamespace(int typeDef) => NamespaceOverride?.Invoke(typeDef) ?? _md.GetString(_md.Types[typeDef].NamespaceIndex);

    private int[]? _declaring;

    public int Declaring(int typeDef)
    {
        if (_declaring is null)
        {
            var depths = new int[_md.Types.Length];
            Array.Fill(depths, -1);
            for (int typeIndex = 0; typeIndex < _md.Types.Length; typeIndex++)
            {
                var definition = _md.Types[typeIndex];
                for (int i = 0; i < definition.NestedTypeCount; i++)
                {
                    int nestedIndex = definition.NestedTypesStart + i;
                    if (nestedIndex >= 0 && nestedIndex < _md.NestedTypes.Length)
                    {
                        int nestedType = _md.NestedTypes[nestedIndex];
                        if (nestedType >= 0 && nestedType < depths.Length) depths[nestedType] = typeIndex;
                    }
                }
            }
            _declaring = depths;
        }
        return _declaring[typeDef];
    }

    public static string StripArity(string name)
    {
        int i = name.IndexOf('`');
        return i < 0 ? name : name[..i];
    }

    public static int Arity(string name)
    {
        int i = name.IndexOf('`');
        return i >= 0 && int.TryParse(name.AsSpan(i + 1), out int arity) ? arity : 0;
    }
}
