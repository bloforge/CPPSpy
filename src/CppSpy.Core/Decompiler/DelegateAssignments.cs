namespace CppSpy.Core.Decompiler;

internal static class DelegateAssignments
{
    public static void Fold(List<Node> body, Func<CallExpr, bool?> combineOrRemove) => Fold(body, body, combineOrRemove);

    private static void Fold(List<Node> list, List<Node> method, Func<CallExpr, bool?> combineOrRemove)
    {
        for (int i = 0; i < list.Count; i++)
        {
            foreach (var nested in Children(list[i])) Fold(nested, method, combineOrRemove);
            if (Match(list, i, method, combineOrRemove) is not { } found) continue;
            list.RemoveRange(i, found.Length);
            list.Insert(i, new StmtNode(found.Statement));
        }
    }

    private static (DelegateAssign Statement, int Length)? Match(List<Node> list, int i, List<Node> method, Func<CallExpr, bool?> combineOrRemove)
    {
        if (i + 1 >= list.Count) return null;
        if (list[i] is not StmtNode { Stmt: Assign { Dst: var combined, Value: CallExpr { Args.Count: 2 } call } }) return null;
        if (combineOrRemove(call) is not { } add) return null;
        if (list[i + 1] is not IfNode { Else: not null } check) return null;
        var (present, absent) = NonNullBranches(check, combined);
        if (present is null || absent is null) return null;
        var target = call.Args[0];
        if (present is [StmtNode { Stmt: StoreStmt { IsLValue: true } kept }] && absent is [StmtNode { Stmt: StoreStmt { IsLValue: true } cleared }]
            && kept.Address == target && cleared.Address == target && Mentions(kept.Value, combined) && IsNull(cleared.Value)
            && UsedOnlyIn(method, combined, list[i], list[i + 1]))
            return (new DelegateAssign(target, call.Args[1], add) { Addr = list[i] is StmtNode first ? first.Stmt.Addr : 0 }, 2);
        if (i + 2 < list.Count && present is [StmtNode { Stmt: Assign { Dst: var cast } castAssign }] && absent is [StmtNode { Stmt: Assign nullAssign }]
            && nullAssign.Dst == cast && Mentions(castAssign.Value, combined) && IsNull(nullAssign.Value)
            && list[i + 2] is StmtNode { Stmt: StoreStmt { IsLValue: true } store } && store.Address == target && store.Value is VarRef { Var: var stored } && stored == cast
            && UsedOnlyIn(method, combined, list[i], list[i + 1]) && UsedOnlyIn(method, cast, list[i + 1], list[i + 2]))
            return (new DelegateAssign(target, call.Args[1], add) { Addr = ((StmtNode)list[i]).Stmt.Addr }, 3);
        return null;
    }

    private static (List<Node>? Present, List<Node>? Absent) NonNullBranches(IfNode check, Var combined) => check.Cond switch
    {
        Cmp { Cc: Cc.Ne, A: VarRef { Var: var left }, B: var right } when left == combined && IsNull(right) => (check.Then, check.Else),
        Cmp { Cc: Cc.Eq, A: VarRef { Var: var left }, B: var right } when left == combined && IsNull(right) => (check.Else, check.Then),
        _ => (null, null),
    };

    private static bool IsNull(Expr expression) => expression is NullConst or Const { Value: 0 };

    private static bool Mentions(Expr expression, Var variable)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var used } && used == variable) found = true; });
        return found;
    }

    private static bool UsedOnlyIn(List<Node> method, Var variable, Node first, Node second)
    {
        int uses = 0;
        Count(method, variable, first, second, ref uses);
        return uses == 0;
    }

    private static void Count(List<Node> nodes, Var variable, Node first, Node second, ref int uses)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node, first) || ReferenceEquals(node, second)) continue;
            foreach (var expression in Expressions(node)) if (Mentions(expression, variable)) uses++;
            if (node is StmtNode { Stmt: var statement } && statement.Defs().Contains(variable)) uses++;
            foreach (var nested in Children(node)) Count(nested, variable, first, second, ref uses);
        }
    }

    private static IEnumerable<Expr> Expressions(Node node)
    {
        switch (node)
        {
            case StmtNode stmtNode: foreach (var operand in stmtNode.Stmt.Operands()) yield return operand; break;
            case IfNode ifNode: yield return ifNode.Cond; break;
            case WhileNode { Cond: { } whileCond }: yield return whileCond; break;
            case DoWhileNode doWhileNode: yield return doWhileNode.Cond; break;
            case ForNode forNode: yield return forNode.Cond; break;
            case ForEachNode forEachNode: yield return forEachNode.Collection; break;
            case SwitchNode switchNode: yield return switchNode.Value; break;
            case ReturnNode { Value: { } returned }: yield return returned; break;
            case ThrowNode throwNode: yield return throwNode.Value; break;
        }
    }

    private static IEnumerable<List<Node>> Children(Node node)
    {
        switch (node)
        {
            case IfNode ifNode: yield return ifNode.Then; if (ifNode.Else is not null) yield return ifNode.Else; break;
            case WhileNode whileNode: yield return whileNode.Body; break;
            case DoWhileNode doWhileNode: yield return doWhileNode.Body; break;
            case ForNode forNode: yield return forNode.Init; yield return forNode.Step; yield return forNode.Body; break;
            case ForEachNode forEachNode: yield return forEachNode.Body; break;
            case SwitchNode switchNode:
                foreach (var switchCase in switchNode.Cases) yield return switchCase.Body;
                if (switchNode.Default is not null) yield return switchNode.Default;
                break;
            case TryNode tryNode: yield return tryNode.Body; yield return tryNode.Handler; break;
        }
    }
}
