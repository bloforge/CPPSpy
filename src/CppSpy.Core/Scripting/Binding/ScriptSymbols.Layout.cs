using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    private Il2CppModel? _model;

    public Il2CppModel Model => _model ??= new Il2CppModel(Program);

    public uint InstanceSize(int typeDef) => (uint)Model.Layout(typeDef).Size;

    public (uint Size, uint Align)? StorageOf(CsType type) => type.Kind switch
    {
        CsTypeKind.Bool or CsTypeKind.SByte or CsTypeKind.Byte => (1u, 1u),
        CsTypeKind.Char or CsTypeKind.Short or CsTypeKind.UShort => (2u, 2u),
        CsTypeKind.Int or CsTypeKind.UInt or CsTypeKind.Float => (4u, 4u),
        CsTypeKind.Long or CsTypeKind.ULong or CsTypeKind.Double or CsTypeKind.IntPtr or CsTypeKind.UIntPtr => (8u, 8u),
        CsTypeKind.String or CsTypeKind.Object or CsTypeKind.Class or CsTypeKind.Interface or CsTypeKind.Array => (8u, 8u),
        CsTypeKind.Enum when type.Element is { } underlying => StorageOf(underlying),
        CsTypeKind.Struct when type.TypeDef >= 0 && Model.Layout(type.TypeDef) is { SizeKnown: true } layout => ((uint)layout.Size, (uint)layout.Align),
        _ => null,
    };
}
