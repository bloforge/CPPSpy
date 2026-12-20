using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed record CsType(CsTypeKind Kind, string Name, int TypeDef, TypeRef? Ref, CsType? Element)
{
    public bool IsReference => Kind is CsTypeKind.String or CsTypeKind.Object or CsTypeKind.Class or CsTypeKind.Interface or CsTypeKind.Array or CsTypeKind.Null;

    public bool IsNumeric => Kind is >= CsTypeKind.SByte and <= CsTypeKind.Double or CsTypeKind.IntPtr or CsTypeKind.UIntPtr;

    public bool IsIntegral => Kind is >= CsTypeKind.SByte and <= CsTypeKind.ULong or CsTypeKind.IntPtr or CsTypeKind.UIntPtr;
}
