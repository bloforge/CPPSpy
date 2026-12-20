namespace CppSpy.Core.Decompiler;

internal static class TryShape
{
    public static bool IsFinally(TryNode tryNode)
    {
        var handler = tryNode.Handler;
        if (tryNode.Kind != HandlerKind.Cleanup || handler.Count == 0 || handler[^1] is not RethrowNode) return false;
        return !ContainsJump(handler.Take(handler.Count - 1));
    }

    public static List<Node> FinallyBody(TryNode tryNode) =>
        tryNode.Handler.Take(tryNode.Handler.Count - 1).ToList();

    public static int TrailingCopy(TryNode tryNode, List<Node> siblings, int start)
    {
        if (!IsFinally(tryNode) || LeavesEarly(tryNode.Body, insideLoop: false)) return 0;
        var body = FinallyBody(tryNode);
        if (body.Count == 0 || start < 0 || start + body.Count > siblings.Count) return 0;
        for (int i = 0; i < body.Count; i++) if (!Same(body[i], siblings[start + i])) return 0;
        return body.Count;
    }

    private static bool LeavesEarly(IEnumerable<Node> nodes, bool insideLoop) => nodes.Any(node => node switch
    {
        ReturnNode or GotoNode or LabelNode => true,
        BreakNode or ContinueNode => !insideLoop,
        IfNode ifNode => LeavesEarly(ifNode.Then, insideLoop) || ifNode.Else is not null && LeavesEarly(ifNode.Else, insideLoop),
        WhileNode whileNode => LeavesEarly(whileNode.Body, true),
        DoWhileNode doWhileNode => LeavesEarly(doWhileNode.Body, true),
        ForNode forNode => LeavesEarly(forNode.Init, insideLoop) || LeavesEarly(forNode.Step, true) || LeavesEarly(forNode.Body, true),
        ForEachNode forEachNode => LeavesEarly(forEachNode.Body, true),
        SwitchNode switchNode => switchNode.Cases.Any(switchCase => LeavesEarly(switchCase.Body, insideLoop)) || switchNode.Default is not null && LeavesEarly(switchNode.Default, insideLoop),
        TryNode inner => LeavesEarly(inner.Body, insideLoop) || LeavesEarly(inner.Handler, insideLoop),
        _ => false,
    });

    private static bool Same(Node left, Node right) => (left, right) switch
    {
        (StmtNode first, StmtNode second) => Same(first.Stmt, second.Stmt),
        (IfNode first, IfNode second) => first.Cond.Equals(second.Cond) && Same(first.Then, second.Then) && Same(first.Else ?? new List<Node>(), second.Else ?? new List<Node>()),
        _ => false,
    };

    private static bool Same(List<Node> left, List<Node> right) => left.Count == right.Count && left.Zip(right).All(pair => Same(pair.First, pair.Second));

    private static bool Same(Stmt left, Stmt right) => (left, right) switch
    {
        (ExprStmt first, ExprStmt second) => first.Value.Equals(second.Value),
        (Assign first, Assign second) => first.Dst == second.Dst && first.Value.Equals(second.Value),
        (StoreStmt first, StoreStmt second) => first.Bytes == second.Bytes && first.IsLValue == second.IsLValue && first.Address.Equals(second.Address) && first.Value.Equals(second.Value),
        _ => false,
    };

    private static bool ContainsJump(IEnumerable<Node> nodes) => nodes.Any(node => node switch
    {
        ReturnNode or BreakNode or ContinueNode or GotoNode or RethrowNode => true,
        IfNode ifNode => ContainsJump(ifNode.Then) || ifNode.Else is not null && ContainsJump(ifNode.Else),
        WhileNode whileNode => ContainsJump(whileNode.Body),
        DoWhileNode doWhileNode => ContainsJump(doWhileNode.Body),
        ForNode forNode => ContainsJump(forNode.Init) || ContainsJump(forNode.Step) || ContainsJump(forNode.Body),
        ForEachNode forEachNode => ContainsJump(forEachNode.Body),
        SwitchNode switchNode => switchNode.Cases.Any(switchCase => ContainsJump(switchCase.Body)) || switchNode.Default is not null && ContainsJump(switchNode.Default),
        TryNode tryNode => ContainsJump(tryNode.Body) || ContainsJump(tryNode.Handler),
        _ => false,
    });
}
