namespace CppSpy.Core.Decompiler;

internal static class LambdaCaches
{
    public static void Fold(List<Node> body, IdiomLookup lookup)
    {
        bool changed = true;
        for (int round = 0; changed && round < 64; round++)
        {
            changed = false;
            foreach (var list in NodeTree.Lists(body))
                for (int i = 0; i + 1 < list.Count; i++)
                    if (FoldAt(body, list, i, lookup)) changed = true;
        }
    }

    private static bool FoldAt(List<Node> body, List<Node> list, int i, IdiomLookup lookup)
    {
        if (list[i] is not StmtNode { Stmt: Assign { Value: StaticFieldAccess cache } read } || !lookup.IsLambdaCache(cache.FieldIndex)) return false;
        var cached = read.Dst;
        if (list[i + 1] is not IfNode check || Missing(check, cached) is not { } missing) return false;
        var present = ReferenceEquals(missing, check.Then) ? check.Else : check.Then;
        if (missing.Count < 2 || missing[0] is not StmtNode { Stmt: Assign { Value: NewWithCtor created } made } || !IsCachedDelegate(created, lookup)) return false;
        if (missing[1] is not StmtNode { Stmt: StoreStmt { IsLValue: true, Address: StaticFieldAccess stored, Value: VarRef { Var: var storedVar } } }
            || stored.FieldIndex != cache.FieldIndex || storedVar != made.Dst) return false;
        var fresh = made.Dst;
        var rest = missing.Skip(2).ToList();
        var counts = NodeTree.Count(body);
        if (counts.DefsOf(fresh) == 1 && counts.DefsOf(cached) == 1)
        {
            List<Node> tail;
            int end;
            if (present is not null) { tail = present; end = i + 2; }
            else
            {
                if (rest.Count == 0 || !EndsInJump(rest[^1])) return false;
                tail = list.Skip(i + 2).ToList();
                end = list.Count;
            }
            var expected = Rewrite(tail, cached, created);
            var actual = Rewrite(rest, fresh, created);
            bool Unused(Var variable) => counts.UsesOf(variable) == 0 && counts.DefsOf(variable) == 1;
            if (expected is null || actual is null || !NodeTree.Same(expected, actual, (a, b) => a == b || Unused(a) && Unused(b))) return false;
            if (!UsedOnlyIn(counts, cached, 1, tail) || !UsedOnlyIn(counts, fresh, 1, rest)) return false;
            list.RemoveRange(i, end - i);
            list.InsertRange(i, expected);
            return true;
        }
        if (present is null && rest is [StmtNode { Stmt: Assign { Dst: var merged, Value: VarRef { Var: var copied } } }] && merged == cached && copied == fresh && counts.DefsOf(fresh) == 1)
        {
            list[i] = new StmtNode(new Assign(cached, created) { Addr = read.Addr, Block = read.Block });
            list.RemoveAt(i + 1);
            return true;
        }
        if (present is null && rest.Count == 0 && fresh == cached && counts.DefsOf(cached) == 2)
        {
            list[i] = new StmtNode(new Assign(cached, created) { Addr = read.Addr, Block = read.Block });
            list.RemoveAt(i + 1);
            return true;
        }
        return false;
    }

    private static List<Node>? Missing(IfNode check, Var cached) => check.Cond switch
    {
        Cmp { Cc: Cc.Eq, A: VarRef { Var: var left }, B: Const { Value: 0 } or NullConst } when left == cached => check.Then,
        Cmp { Cc: Cc.Ne, A: VarRef { Var: var left }, B: Const { Value: 0 } or NullConst } when left == cached && check.Else is not null => check.Else,
        _ => null,
    };

    private static bool IsCachedDelegate(NewWithCtor created, IdiomLookup lookup) => created.Args switch
    {
        [StaticFieldAccess singleton, MethodInfoOf] => lookup.IsLambdaSingleton(singleton.FieldIndex),
        [Const { Value: 0 } or NullConst, MethodInfoOf] => true,
        _ => false,
    };

    private static bool EndsInJump(Node node) => node is ReturnNode or BreakNode or ContinueNode or GotoNode or ThrowNode or RethrowNode;

    private static List<Node>? Rewrite(List<Node> nodes, Var variable, Expr value)
    {
        var result = new List<Node>();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case StmtNode stmtNode:
                    if (NodeTree.Map(stmtNode.Stmt, expression => NodeTree.Substitute(expression, variable, value)) is not { } mapped) return null;
                    result.Add(new StmtNode(mapped));
                    break;
                case ReturnNode returnNode: result.Add(new ReturnNode(returnNode.Value is null ? null : NodeTree.Substitute(returnNode.Value, variable, value))); break;
                case BreakNode or ContinueNode or GotoNode or LabelNode: result.Add(node); break;
                default:
                    if (NodeTree.Expressions(node).Any(expression => NodeTree.Mentions(expression, variable))) return null;
                    if (NodeTree.Children(node).Any(nested => NodeTree.Count(nested).UsesOf(variable) > 0)) return null;
                    result.Add(node);
                    break;
            }
        }
        return result;
    }

    private static bool UsedOnlyIn(NodeTree.Counts counts, Var variable, int outside, List<Node> region) =>
        counts.UsesOf(variable) == outside + NodeTree.Count(region).UsesOf(variable);
}
