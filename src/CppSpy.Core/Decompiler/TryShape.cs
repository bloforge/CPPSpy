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
