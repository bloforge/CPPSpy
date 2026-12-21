using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    private readonly Dictionary<string, List<int>> _topLevel = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private Dictionary<string, TypeRef>? _instances;
    private Dictionary<string, GenericMethodInfo>? _genericMethods;

    public ScriptSymbols(Il2CppProgram program)
    {
        Program = program;
        for (int t = 0; t < program.Types.Length; t++)
        {
            if (program.Types[t].DeclaringIndex >= 0) continue;
            string key = Qualify(program.Types[t].Namespace, program.Types[t].RawName);
            if (!_topLevel.TryGetValue(key, out var list)) _topLevel[key] = list = new List<int>();
            list.Add(t);
        }
    }

    public Il2CppProgram Program { get; }

    public static string Qualify(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    public IReadOnlyList<int> TopLevelTypes(string qualifiedName) =>
        _topLevel.TryGetValue(qualifiedName, out var list) ? list : Array.Empty<int>();

    public int? NestedType(int outer, string name)
    {
        foreach (int nested in Program.Types[outer].Nested)
            if (Program.Types[nested].Name == name) return nested;
        return null;
    }

    public int? TypeDefinition(string dottedName)
    {
        var top = TopLevelTypes(dottedName);
        if (top.Count > 0) return top[0];
        int dot = dottedName.LastIndexOf('.');
        if (dot < 0) return null;
        if (TypeDefinition(dottedName[..dot]) is not { } outer) return null;
        return NestedType(outer, dottedName[(dot + 1)..]);
    }

    public TypeRef? ByvalType(int typeDef)
    {
        if (typeDef < 0 || typeDef >= Program.Meta.Types.Length) return null;
        var type = Program.TypeTable.Get(Program.Meta.Types[typeDef].ByvalTypeIndex);
        return type.Code == 0 ? null : type;
    }

    public TypeRef? TypeAt(int ilTypeIndex)
    {
        var type = Program.TypeTable.Get(ilTypeIndex);
        return type.Code == 0 ? null : type;
    }

    public CsType? StringType => PredefinedClass("System.String", Et.String, CsTypeKind.String, "string");

    public CsType? ObjectType => PredefinedClass("System.Object", Et.Object, CsTypeKind.Object, "object");



    private CsType? PredefinedClass(string name, byte code, CsTypeKind kind, string display)
    {
        if (TypeDefinition(name) is not { } def) return null;
        var reference = new TypeRef { Code = code, TypeDef = def };
        return new CsType(kind, display, def, reference, null);
    }

    public TypeRef? ClassRefOf(CsType type)
    {
        if (type.Ref is { } known && type.Kind is not (CsTypeKind.Array or CsTypeKind.Null)) return known;
        if (SystemClassName(type.Kind) is not { } systemName) return type.Ref;
        return TypeDefinition(systemName) is { } def ? ByvalType(def) : null;
    }

    public TypeRef? ReceiverOf(CsType type) =>
        type.Kind is >= CsTypeKind.Bool and <= CsTypeKind.Double && SystemClassName(type.Kind) is { } name && TypeDefinition(name) is { } def
            ? new TypeRef { Code = Et.ValueType, TypeDef = def }
            : ClassRefOf(type);

    private static string? SystemClassName(CsTypeKind kind) => kind switch
    {
        CsTypeKind.Bool => "System.Boolean",
        CsTypeKind.Char => "System.Char",
        CsTypeKind.SByte => "System.SByte",
        CsTypeKind.Byte => "System.Byte",
        CsTypeKind.Short => "System.Int16",
        CsTypeKind.UShort => "System.UInt16",
        CsTypeKind.Int => "System.Int32",
        CsTypeKind.UInt => "System.UInt32",
        CsTypeKind.Long => "System.Int64",
        CsTypeKind.ULong => "System.UInt64",
        CsTypeKind.Float => "System.Single",
        CsTypeKind.Double => "System.Double",
        CsTypeKind.String => "System.String",
        CsTypeKind.Object => "System.Object",
        CsTypeKind.Array => "System.Array",
        _ => null,
    };

    public bool IsGenericDefinition(int typeDef) =>
        typeDef >= 0 && typeDef < Program.Meta.Types.Length && Program.Meta.Types[typeDef].GenericContainerIndex >= 0;

    public CsType? Describe(TypeRef type)
    {
        return type.Code switch
        {
            Et.Void => CsTypes.Void,
            Et.Boolean => CsTypes.Bool,
            Et.Char => CsTypes.Char,
            Et.I1 => CsTypes.SByte,
            Et.U1 => CsTypes.Byte,
            Et.I2 => CsTypes.Short,
            Et.U2 => CsTypes.UShort,
            Et.I4 => CsTypes.Int,
            Et.U4 => CsTypes.UInt,
            Et.I8 => CsTypes.Long,
            Et.U8 => CsTypes.ULong,
            Et.R4 => CsTypes.Float,
            Et.R8 => CsTypes.Double,
            Et.I => CsTypes.IntPtr,
            Et.U => CsTypes.UIntPtr,
            Et.Ptr or Et.FnPtr => CsTypes.IntPtr,
            Et.String => new CsType(CsTypeKind.String, "string", type.TypeDef, type, null),
            Et.Object => new CsType(CsTypeKind.Object, "object", type.TypeDef, type, null),
            Et.Class or Et.ValueType or Et.GenericInst => DescribeClass(type),
            Et.SzArray or Et.Array => DescribeArray(type),
            _ => null,
        };
    }

    private CsType? DescribeClass(TypeRef type)
    {
        int def = type.TypeDef;
        if (def < 0 || def >= Program.Types.Length) return null;
        var info = Program.Types[def];
        string name = Program.TypeTable.Name(type, false);
        if (info.IsEnum)
            return EnumUnderlying(def) is { } underlying ? new CsType(CsTypeKind.Enum, name, def, type, underlying) : null;
        var kind = info.IsInterface ? CsTypeKind.Interface : type.IsValueType ? CsTypeKind.Struct : CsTypeKind.Class;
        return new CsType(kind, name, def, type, null);
    }

    private CsType? DescribeArray(TypeRef type)
    {
        if (type.Element is null || Describe(type.Element) is not { } element) return null;
        return new CsType(CsTypeKind.Array, element.Name + "[]", -1, type, element);
    }

    private CsType? EnumUnderlying(int typeDef)
    {
        var meta = Program.Meta;
        var definition = meta.Types[typeDef];
        for (int k = 0; k < definition.FieldCount; k++)
        {
            int field = definition.FieldStart + k;
            if (meta.GetString(meta.Fields[field].NameIndex) == "value__")
                return Describe(Program.TypeTable.Get(meta.Fields[field].TypeIndex));
        }
        return null;
    }

    public TypeRef RefOf(CsType type)
    {
        if (type.Ref is { } known) return known;
        return new TypeRef
        {
            Code = CodeOf(type.Kind),
            TypeDef = type.TypeDef,
            Element = type.Element is null ? null : RefOf(type.Element),
        };
    }

    private static byte CodeOf(CsTypeKind kind) => kind switch
    {
        CsTypeKind.Void => Et.Void,
        CsTypeKind.Bool => Et.Boolean,
        CsTypeKind.Char => Et.Char,
        CsTypeKind.SByte => Et.I1,
        CsTypeKind.Byte => Et.U1,
        CsTypeKind.Short => Et.I2,
        CsTypeKind.UShort => Et.U2,
        CsTypeKind.Int => Et.I4,
        CsTypeKind.UInt => Et.U4,
        CsTypeKind.Long => Et.I8,
        CsTypeKind.ULong => Et.U8,
        CsTypeKind.Float => Et.R4,
        CsTypeKind.Double => Et.R8,
        CsTypeKind.IntPtr => Et.I,
        CsTypeKind.UIntPtr => Et.U,
        CsTypeKind.String => Et.String,
        CsTypeKind.Object or CsTypeKind.Null => Et.Object,
        CsTypeKind.Enum or CsTypeKind.Struct => Et.ValueType,
        CsTypeKind.Array => Et.SzArray,
        _ => Et.Class,
    };
}
