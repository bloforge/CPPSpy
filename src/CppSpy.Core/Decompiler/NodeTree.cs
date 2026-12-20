namespace CppSpy.Core.Decompiler;

internal static class NodeTree
{
    public static List<Node> Clone(List<Node> nodes) => nodes.Select(Clone).ToList();

    private static Node Clone(Node node) => node switch
    {
        IfNode ifNode => new IfNode(ifNode.Cond, Clone(ifNode.Then), ifNode.Else is null ? null : Clone(ifNode.Else)),
        WhileNode whileNode => new WhileNode(whileNode.Cond, Clone(whileNode.Body)),
        ForEachNode forEachNode => new ForEachNode(forEachNode.Item, forEachNode.Collection, Clone(forEachNode.Body)),
        DoWhileNode doWhileNode => new DoWhileNode(Clone(doWhileNode.Body), doWhileNode.Cond),
        ForNode forNode => new ForNode(Clone(forNode.Init), forNode.Cond, Clone(forNode.Step), Clone(forNode.Body)),
        SwitchNode switchNode => new SwitchNode(switchNode.Value, switchNode.Cases.Select(c => new SwitchCase(c.Values, Clone(c.Body), c.Texts)).ToList(), switchNode.Default is null ? null : Clone(switchNode.Default)),
        TryNode tryNode => new TryNode(Clone(tryNode.Body), Clone(tryNode.Handler), tryNode.Kind, tryNode.HandlerAddress) { CatchType = tryNode.CatchType },
        ReturnNode returnNode => new ReturnNode(returnNode.Value),
        ThrowNode throwNode => new ThrowNode(throwNode.Value),
        _ => node,
    };

    public static IEnumerable<List<Node>> Children(Node node)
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

    public static IEnumerable<Expr> Expressions(Node node)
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

    public static void EachList(List<Node> nodes, Action<List<Node>> action)
    {
        foreach (var node in nodes)
            foreach (var nested in Children(node)) EachList(nested, action);
        action(nodes);
    }

    public static List<List<Node>> Lists(List<Node> root)
    {
        var lists = new List<List<Node>>();
        EachList(root, lists.Add);
        return lists;
    }

    public static Counts Count(List<Node> root)
    {
        var counts = new Counts();
        Count(root, counts);
        return counts;
    }

    private static void Count(List<Node> nodes, Counts counts)
    {
        foreach (var node in nodes)
        {
            foreach (var expression in Expressions(node)) ExprUtil.CountVars(expression, counts.Uses);
            if (node is StmtNode { Stmt: var statement }) foreach (var defined in statement.Defs()) counts.Defs[defined] = counts.Defs.GetValueOrDefault(defined) + 1;
            if (node is ForEachNode forEachNode) counts.Defs[forEachNode.Item] = counts.Defs.GetValueOrDefault(forEachNode.Item) + 2;
            foreach (var nested in Children(node)) Count(nested, counts);
        }
    }

    public static Stmt? Map(Stmt statement, Func<Expr, Expr> mapper)
    {
        Stmt? copy = statement switch
        {
            Assign assign => new Assign(assign.Dst, mapper(assign.Value)),
            StoreStmt store => new StoreStmt(mapper(store.Address), mapper(store.Value), store.Bytes, store.IsFloat) { IsLValue = store.IsLValue, CallArgHint = store.CallArgHint },
            ExprStmt exprStmt => new ExprStmt(mapper(exprStmt.Value)),
            DelegateAssign delegateAssign => new DelegateAssign(mapper(delegateAssign.Target), mapper(delegateAssign.Handler), delegateAssign.Add),
            _ => null,
        };
        if (copy is null) return null;
        copy.Addr = statement.Addr;
        copy.Block = statement.Block;
        return copy;
    }

    public static bool Same(List<Node> first, List<Node> second, Func<Var, Var, bool>? sameTarget = null) =>
        first.Count == second.Count && first.Zip(second).All(pair => Same(pair.First, pair.Second, sameTarget ?? ((a, b) => a == b)));

    private static bool Same(Node first, Node second, Func<Var, Var, bool> sameTarget) => (first, second) switch
    {
        (StmtNode a, StmtNode b) => Same(a.Stmt, b.Stmt, sameTarget),
        (ReturnNode a, ReturnNode b) => Equals(a.Value, b.Value),
        (ThrowNode a, ThrowNode b) => a.Value.Equals(b.Value),
        (BreakNode, BreakNode) or (ContinueNode, ContinueNode) or (RethrowNode, RethrowNode) => true,
        (GotoNode a, GotoNode b) => a.Target == b.Target,
        (IfNode a, IfNode b) => a.Cond.Equals(b.Cond) && Same(a.Then, b.Then, sameTarget) && (a.Else is null ? b.Else is null : b.Else is not null && Same(a.Else, b.Else, sameTarget)),
        _ => false,
    };

    private static bool Same(Stmt first, Stmt second, Func<Var, Var, bool> sameTarget) => (first, second) switch
    {
        (Assign a, Assign b) => sameTarget(a.Dst, b.Dst) && a.Value.Equals(b.Value),
        (StoreStmt a, StoreStmt b) => a.IsLValue == b.IsLValue && a.Bytes == b.Bytes && a.Address.Equals(b.Address) && a.Value.Equals(b.Value),
        (ExprStmt a, ExprStmt b) => a.Value.Equals(b.Value),
        _ => false,
    };

    public static bool Mentions(Expr expression, Var variable)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var used } && used == variable) found = true; });
        return found;
    }

    public static Expr Substitute(Expr expression, Var variable, Expr value) =>
        ExprUtil.Map(expression, node => node is VarRef { Var: var used } && used == variable ? value : node);

    internal sealed class Counts
    {
        public Dictionary<Var, int> Uses { get; } = new();
        public Dictionary<Var, int> Defs { get; } = new();
        public int UsesOf(Var variable) => Uses.GetValueOrDefault(variable);
        public int DefsOf(Var variable) => Defs.GetValueOrDefault(variable);
    }
}
