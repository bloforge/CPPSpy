namespace CppSpy.Core.Decompiler;

internal static class IfElseTernaries
{
    private const int MaxSize = 12;

    public static void Fold(List<Node> body)
    {
        foreach (var list in NodeTree.Lists(body))
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is IfNode ifNode && TryFold(ifNode) is { } replacement) list[i] = replacement;
            }
        }
    }

    private static Node? TryFold(IfNode ifNode)
    {
        if (ifNode.Else is not { Count: 1 } elseBody || ifNode.Then.Count != 1) return null;
        switch (ifNode.Then[0], elseBody[0])
        {
            case (ReturnNode { Value: { } whenTrueValue }, ReturnNode { Value: { } whenFalseValue }) when IsSelectable(whenTrueValue, whenFalseValue):
                return new ReturnNode(new Select(ifNode.Cond, whenTrueValue, whenFalseValue));
            case (StmtNode { Stmt: Assign whenTrue }, StmtNode { Stmt: Assign whenFalse }) when ReferenceEquals(whenTrue.Dst, whenFalse.Dst) && IsSelectable(whenTrue.Value, whenFalse.Value):
                {
                    var assign = new Assign(whenTrue.Dst, new Select(ifNode.Cond, whenTrue.Value, whenFalse.Value)) { Addr = whenTrue.Addr, Block = whenTrue.Block };
                    if (ReferenceEquals(assign.Dst.Def, whenTrue) || ReferenceEquals(assign.Dst.Def, whenFalse)) assign.Dst.Def = assign;
                    return new StmtNode(assign);
                }
            default:
                return null;
        }
    }

    private static bool IsSelectable(Expr whenTrue, Expr whenFalse)
    {
        if (whenTrue is BoolConst && whenFalse is BoolConst) return false;
        return IsShortAndPure(whenTrue) && IsShortAndPure(whenFalse);
    }

    private static bool IsShortAndPure(Expr expression)
    {
        int size = 0;
        bool pure = true;
        ExprUtil.Visit(expression, node =>
        {
            size++;
            if (node is Undef or Intrinsic or AddrOf) pure = false;
        });
        return pure && !ExprUtil.HasCall(expression) && size <= MaxSize;
    }
}
