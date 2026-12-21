using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Patching;

internal sealed class ScriptTypeIndexes
{
    private readonly Dictionary<(byte Code, int TypeDef), int> _indexes = new();
    private readonly Dictionary<(byte Code, int TypeDef), int> _byRefs = new();
    private readonly int _typesCount;

    public ScriptTypeIndexes(Il2CppProgram program)
    {
        _typesCount = (int)program.Reg.TypesCount;
        for (int i = 0; i < _typesCount; i++)
        {
            var type = program.TypeTable.Get(i);
            if (type.Args.Length > 0 || type.Element is not null) continue;
            (type.ByRef ? _byRefs : _indexes).TryAdd((type.Code, type.TypeDef), i);
        }
    }

    public Result<int> Find(CsType type, IReadOnlyDictionary<string, int> newClasses)
    {
        if (type.Kind == CsTypeKind.Class && type.TypeDef < 0 && newClasses.TryGetValue(type.Name, out int added)) return Result<int>.Ok(added);
        return Lookup(type, _indexes, "has no il2cpp type in this build");
    }

    public Result<int> FindByRef(CsType type) => Lookup(type, _byRefs, "has no byref il2cpp type in this build");

    private static Result<int> Lookup(CsType type, IReadOnlyDictionary<(byte Code, int TypeDef), int> table, string missing)
    {
        if (Code(type) is not { } code) return Result<int>.Fail($"{type.Name} is not supported as a type of a new script class");
        int typeDef = type.Kind is CsTypeKind.Class or CsTypeKind.Interface or CsTypeKind.Struct or CsTypeKind.Enum ? type.TypeDef : -1;
        if (typeDef < 0 && type.Kind is CsTypeKind.Class or CsTypeKind.Interface or CsTypeKind.Struct or CsTypeKind.Enum) return Result<int>.Fail($"{type.Name} has no type definition in this build");
        return table.TryGetValue((code, typeDef), out int index) ? Result<int>.Ok(index) : Result<int>.Fail($"{type.Name} {missing}");
    }

    private static byte? Code(CsType type) => type.Kind switch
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
        CsTypeKind.Object => Et.Object,
        CsTypeKind.Class or CsTypeKind.Interface => Et.Class,
        CsTypeKind.Struct or CsTypeKind.Enum => Et.ValueType,
        _ => null,
    };
}
