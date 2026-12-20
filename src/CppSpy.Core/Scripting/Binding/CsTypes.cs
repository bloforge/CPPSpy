namespace CppSpy.Core.Scripting.Binding;

public static class CsTypes
{
    public static readonly CsType Void = new(CsTypeKind.Void, "void", -1, null, null);
    public static readonly CsType Bool = new(CsTypeKind.Bool, "bool", -1, null, null);
    public static readonly CsType Char = new(CsTypeKind.Char, "char", -1, null, null);
    public static readonly CsType SByte = new(CsTypeKind.SByte, "sbyte", -1, null, null);
    public static readonly CsType Byte = new(CsTypeKind.Byte, "byte", -1, null, null);
    public static readonly CsType Short = new(CsTypeKind.Short, "short", -1, null, null);
    public static readonly CsType UShort = new(CsTypeKind.UShort, "ushort", -1, null, null);
    public static readonly CsType Int = new(CsTypeKind.Int, "int", -1, null, null);
    public static readonly CsType UInt = new(CsTypeKind.UInt, "uint", -1, null, null);
    public static readonly CsType Long = new(CsTypeKind.Long, "long", -1, null, null);
    public static readonly CsType ULong = new(CsTypeKind.ULong, "ulong", -1, null, null);
    public static readonly CsType Float = new(CsTypeKind.Float, "float", -1, null, null);
    public static readonly CsType Double = new(CsTypeKind.Double, "double", -1, null, null);
    public static readonly CsType IntPtr = new(CsTypeKind.IntPtr, "IntPtr", -1, null, null);
    public static readonly CsType UIntPtr = new(CsTypeKind.UIntPtr, "UIntPtr", -1, null, null);
    public static readonly CsType Null = new(CsTypeKind.Null, "null", -1, null, null);
}
