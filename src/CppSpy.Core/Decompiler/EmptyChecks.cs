namespace CppSpy.Core.Decompiler;

internal static class EmptyChecks
{
    public static void Remove(List<Node> body)
    {
        foreach (var list in NodeTree.Lists(body)) list.RemoveAll(IsEmptyClassCheck);
    }

    private static bool IsEmptyClassCheck(Node node)
    {
        if (node is not IfNode { Then.Count: 0 } check || check.Else is { Count: > 0 }) return false;
        bool classRead = false;
        bool other = false;
        ExprUtil.Visit(check.Cond, expression =>
        {
            if (expression is Load load) { if (Reads(load.Addr)) classRead = true; else other = true; }
            else if (expression is not (ClassOf or Const or Bin or Cmp or Trunc or Ext or BoolNot or BoolAnd or BoolOr)) other = true;
        });
        return classRead && !other;
    }

    private static bool Reads(Expr address) => address is ClassOf || address is Bin { Op: BinOp.Add, A: ClassOf, B: Const };
}
