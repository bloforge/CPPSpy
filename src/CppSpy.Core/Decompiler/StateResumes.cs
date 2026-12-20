namespace CppSpy.Core.Decompiler;

internal static class StateResumes
{
    public static void Fold(List<Node> body)
    {
        var gotos = new Dictionary<Block, int>();
        NodeTree.EachList(body, nodes =>
        {
            foreach (var node in nodes)
                if (node is GotoNode gotoNode) gotos[gotoNode.Target] = gotos.GetValueOrDefault(gotoNode.Target) + 1;
        });
        NodeTree.EachList(body, nodes => FoldList(nodes, gotos));
    }

    private static void FoldList(List<Node> nodes, Dictionary<Block, int> gotos)
    {
        if (nodes is not [.., GotoNode jump] || gotos.GetValueOrDefault(jump.Target) != 1) return;
        for (int i = 0; i < nodes.Count - 1; i++)
        {
            if (nodes[i] is not IfNode { Else: null } outer || outer.Then is not [IfNode { Else: null } inner, ..]) continue;
            int label = inner.Then.FindIndex(node => node is LabelNode labelNode && labelNode.Target == jump.Target);
            if (label <= 0 || !IsStateSplit(outer.Cond, inner.Cond)) continue;
            var resumed = nodes.GetRange(i + 1, nodes.Count - i - 2);
            var ahead = inner.Then.GetRange(0, label);
            var behind = inner.Then.GetRange(label + 1, inner.Then.Count - label - 1);
            var rest = outer.Then.Skip(1).ToList();
            if (resumed.Count == 0 || ahead.Count == 0 || rest.Count == 0 || !EndsFlow(behind) || !EndsFlow(rest) || HasLabel(resumed) || HasLabel(ahead) || HasLabel(behind) || HasLabel(rest)) continue;
            var resume = new IfNode(Invert(outer.Cond), resumed, [new IfNode(inner.Cond, ahead, rest)]);
            nodes.RemoveRange(i, nodes.Count - i);
            nodes.Add(resume);
            nodes.AddRange(behind);
            gotos[jump.Target] = 0;
            return;
        }
    }

    private static bool IsStateSplit(Expr outerCond, Expr innerCond) =>
        StateTest(outerCond, out var outerState, out var outerValue, out bool outerEqual)
        && StateTest(innerCond, out var innerState, out var innerValue, out bool innerEqual)
        && outerState == innerState && !outerEqual && innerEqual && innerValue != outerValue;

    private static bool StateTest(Expr cond, out Expr state, out long value, out bool equal)
    {
        bool negated = cond is BoolNot;
        var test = cond is BoolNot { A: var inner } ? inner : cond;
        state = null!;
        value = 0;
        equal = false;
        if (test is not Cmp { Cc: Cc.Eq or Cc.Ne, B: Const { Value: var constant } } compare || !IsStateRead(compare.A)) return false;
        state = compare.A;
        value = constant;
        equal = (test is Cmp { Cc: Cc.Eq }) != negated;
        return true;
    }

    private static bool IsStateRead(Expr read) => read is VarRef or Trunc { A: VarRef };

    private static Expr Invert(Expr cond) => cond switch
    {
        BoolNot { A: var inner } => inner,
        Cmp compare => compare with { Cc = compare.Cc == Cc.Eq ? Cc.Ne : Cc.Eq },
        _ => new BoolNot(cond),
    };

    private static bool EndsFlow(List<Node> nodes) => nodes is [.., ReturnNode or ThrowNode or RethrowNode or BreakNode or ContinueNode or GotoNode];

    private static bool HasLabel(List<Node> nodes)
    {
        bool found = false;
        NodeTree.EachList(nodes, list => found |= list.Any(node => node is LabelNode));
        return found;
    }
}
