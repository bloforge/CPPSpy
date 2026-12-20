namespace CppSpy.Core.Decompiler;

public static class NullCoalesce
{
    public static bool TryMatch(Select select, out Expr value, out Expr fallback)
    {
        value = fallback = new Undef();
        if (!TryNullTest(select.Cond, out var tested, out bool whenNotNull)) return false;
        if (tested is Const or NullConst || !CompoundAssignment.IsPure(tested)) return false;
        if (whenNotNull && select.IfTrue.Equals(tested))
        {
            value = tested;
            fallback = select.IfFalse;
            return true;
        }
        if (!whenNotNull && select.IfFalse.Equals(tested))
        {
            value = tested;
            fallback = select.IfTrue;
            return true;
        }
        return false;
    }

    private static bool TryNullTest(Expr condition, out Expr tested, out bool whenNotNull)
    {
        tested = new Undef();
        whenNotNull = false;
        switch (condition)
        {
            case Cmp { IsFloat: false, Cc: Cc.Ne or Cc.Eq } compare:
                if (IsNull(compare.B)) tested = compare.A;
                else if (IsNull(compare.A)) tested = compare.B;
                else return false;
                whenNotNull = compare.Cc == Cc.Ne;
                return true;
            case BoolNot { A: Cmp { IsFloat: false, Cc: Cc.Eq } } negated when TryNullTest(negated.A, out tested, out _):
                whenNotNull = true;
                return true;
            default:
                return false;
        }
    }

    private static bool IsNull(Expr expression) => expression is NullConst or Const { Value: 0 };
}
