namespace CppSpy.Core.Decompiler;

internal static class JunkCleanup
{
    public static bool IsJunkValue(Expr value)
    {
        bool junk = true;
        ExprUtil.Visit(value, node => { if (node is not (Const or NullConst or MethodSpecOf or VarRef or Bin or Load or Trunc or Ext)) junk = false; });
        return junk;
    }

    public static bool RemoveDead(List<Node> body, HashSet<Var> junk)
    {
        if (junk.Count == 0) return true;
        var copies = new Dictionary<Var, List<Var>>();
        var used = new HashSet<Var>();
        var badDefs = new HashSet<Var>();
        Scan(body, copies, used, badDefs);
        var closure = new HashSet<Var>(junk);
        var pending = new Queue<Var>(junk);
        while (pending.Count > 0)
        {
            var variable = pending.Dequeue();
            if (used.Contains(variable) || badDefs.Contains(variable) || variable.Name == "this") return false;
            foreach (var next in copies.GetValueOrDefault(variable) ?? new List<Var>())
                if (closure.Add(next)) pending.Enqueue(next);
        }
        foreach (var list in NodeTree.Lists(body)) list.RemoveAll(node => node is StmtNode { Stmt: Assign assign } && closure.Contains(assign.Dst));
        return true;
    }

    private static void Scan(List<Node> nodes, Dictionary<Var, List<Var>> copies, HashSet<Var> used, HashSet<Var> badDefs)
    {
        foreach (var node in nodes)
        {
            if (node is StmtNode { Stmt: Assign assign } && IsJunkValue(assign.Value))
            {
                ExprUtil.Visit(assign.Value, expression =>
                {
                    if (expression is not VarRef { Var: var source }) return;
                    if (!copies.TryGetValue(source, out var targets)) copies[source] = targets = new List<Var>();
                    targets.Add(assign.Dst);
                });
            }
            else
            {
                foreach (var expression in NodeTree.Expressions(node)) ExprUtil.Visit(expression, part => { if (part is VarRef { Var: var reader }) used.Add(reader); });
                if (node is StmtNode { Stmt: var statement }) foreach (var defined in statement.Defs()) badDefs.Add(defined);
                if (node is ForEachNode forEachNode) badDefs.Add(forEachNode.Item);
            }
            foreach (var nested in NodeTree.Children(node)) Scan(nested, copies, used, badDefs);
        }
    }
}
