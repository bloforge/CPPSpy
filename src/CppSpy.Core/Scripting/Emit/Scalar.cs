using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

internal readonly record struct Scalar(int Size, bool Signed, bool IsFloat)
{
    public bool Wide => Size == 8 && !IsFloat;

    public static Scalar Of(CsType type) => type.Kind switch
    {
        CsTypeKind.Bool or CsTypeKind.Byte => new Scalar(1, false, false),
        CsTypeKind.SByte => new Scalar(1, true, false),
        CsTypeKind.Char or CsTypeKind.UShort => new Scalar(2, false, false),
        CsTypeKind.Short => new Scalar(2, true, false),
        CsTypeKind.Int or CsTypeKind.Enum => new Scalar(4, true, false),
        CsTypeKind.UInt => new Scalar(4, false, false),
        CsTypeKind.Long or CsTypeKind.IntPtr => new Scalar(8, true, false),
        CsTypeKind.ULong or CsTypeKind.UIntPtr => new Scalar(8, false, false),
        CsTypeKind.Float => new Scalar(4, true, true),
        CsTypeKind.Double => new Scalar(8, true, true),
        CsTypeKind.String or CsTypeKind.Object or CsTypeKind.Class or CsTypeKind.Interface or CsTypeKind.Array or CsTypeKind.Null
            => new Scalar(8, false, false),
        CsTypeKind.Struct => throw new EmitException($"struct {type.Name} is not supported in this position"),
        _ => throw new EmitException($"type {type.Name} is not supported here"),
    };

    public string Register(int number) => IsFloat ? Asm.Fp(number, Size == 4) : Asm.Reg(number, Wide);

    public string Memory(bool load, int register, string baseRegister, int offset)
    {
        string name = (Size, Signed, IsFloat, load) switch
        {
            (1, true, false, true) => "ldrsb",
            (1, _, false, true) => "ldrb",
            (1, _, false, false) => "strb",
            (2, true, false, true) => "ldrsh",
            (2, _, false, true) => "ldrh",
            (2, _, false, false) => "strh",
            _ => load ? "ldr" : "str",
        };
        return $"{name} {Register(register)}, [{baseRegister}, #{offset}]";
    }
}
