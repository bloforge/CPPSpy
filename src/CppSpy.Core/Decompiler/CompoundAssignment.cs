namespace CppSpy.Core.Decompiler;

public static class CompoundAssignment
{
    public static bool TryMatch(Expr target, Expr value, out string op, out Expr operand)
    {
        op = string.Empty;
        operand = new Undef();
        if (!IsPure(target)) return false;
        switch (Narrowed(value, target))
        {
            case Bin binary when Narrowed(binary.A, target).Equals(target) && IntegerOperator(binary.Op) is { } integerOp:
                op = integerOp;
                operand = binary.B;
                return true;
            case FBin floatBinary when Narrowed(floatBinary.A, target).Equals(target) && FloatOperator(floatBinary.Op) is { } floatOp:
                op = floatOp;
                operand = floatBinary.B;
                return true;
            default:
                return false;
        }
    }

    private static Expr Narrowed(Expr expression, Expr target) => expression switch
    {
        Ext extend when extend.A.Bits == target.Bits => Narrowed(extend.A, target),
        Trunc truncate when truncate.Width == target.Bits => Narrowed(truncate.A, target),
        _ => expression,
    };

    public static bool IsPure(Expr expression) => expression switch
    {
        VarRef or Const or NullConst or StaticFieldAccess => true,
        FieldAccess field => IsPure(field.Object),
        ArrayElem element => IsPure(element.Array) && IsPure(element.Index),
        Bin binary => IsPure(binary.A) && IsPure(binary.B),
        Trunc truncate => IsPure(truncate.A),
        Ext extend => IsPure(extend.A),
        _ => false,
    };

    private static string? IntegerOperator(BinOp op) => op switch
    {
        BinOp.Add => "+=",
        BinOp.Sub => "-=",
        BinOp.Mul => "*=",
        BinOp.And => "&=",
        BinOp.Or => "|=",
        BinOp.Xor => "^=",
        _ => null,
    };

    private static string? FloatOperator(FOp op) => op switch
    {
        FOp.Add => "+=",
        FOp.Sub => "-=",
        FOp.Mul => "*=",
        FOp.Div => "/=",
        _ => null,
    };
}
