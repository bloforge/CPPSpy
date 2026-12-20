namespace CppSpy.Core.Decompiler;

internal static class LoopGuards
{
    public static void Run(List<Node> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case IfNode ifNode: Run(ifNode.Then); if (ifNode.Else is not null) Run(ifNode.Else); break;
                case WhileNode whileNode: Run(whileNode.Body); Lift(whileNode); break;
                case DoWhileNode doWhileNode: Run(doWhileNode.Body); break;
                case ForNode forNode: Run(forNode.Body); break;
                case ForEachNode forEachNode: Run(forEachNode.Body); break;
                case SwitchNode switchNode:
                    foreach (var switchCase in switchNode.Cases) Run(switchCase.Body);
                    if (switchNode.Default is not null) Run(switchNode.Default);
                    break;
                case TryNode tryNode: Run(tryNode.Body); Run(tryNode.Handler); break;
            }
        }
    }

    private static void Lift(WhileNode loop)
    {
        if (loop.Cond is not null || loop.Body is not [.., IfNode { Else: null or { Count: 0 } } test, BreakNode] || !LeavesBody(test.Then)) return;
        var head = loop.Body.Take(loop.Body.Count - 2);
        var exit = new IfNode(Simplify.Fold(new BoolNot(test.Cond)), new List<Node> { new BreakNode() }, null);
        var rest = test.Then.Count > 0 && test.Then[^1] is ContinueNode ? test.Then.Take(test.Then.Count - 1) : test.Then;
        loop.Body = [.. head, exit, .. rest];
    }

    private static bool LeavesBody(List<Node> nodes) => nodes is [.., ContinueNode or ReturnNode or ThrowNode or RethrowNode or BreakNode or GotoNode];
}
