namespace CppSpy.Core.Decompiler;

internal static class ShortCircuits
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
        for (int i = 1; i < nodes.Count; i++)
        {
            if (nodes[i] is not IfNode target) continue;
            bool inThen = target.Then is [LabelNode, ..];
            if (!inThen && target.Else is not [LabelNode, ..]) continue;
            var label = ((LabelNode)(inThen ? target.Then : target.Else!)[0]).Target;
            int first = i;
            while (first > 0 && JumpsTo(nodes[first - 1], label)) first--;
            int count = i - first;
            if (count == 0 || gotos.GetValueOrDefault(label) != count) continue;
            var jumps = nodes.GetRange(first, count).Cast<IfNode>().ToList();
            target.Cond = inThen ? AnyOf(jumps, target.Cond) : NoneOf(jumps, target.Cond);
            (inThen ? target.Then : target.Else!).RemoveAt(0);
            nodes.RemoveRange(first, count);
            gotos[label] = 0;
            i = first;
        }
    }

    private static bool JumpsTo(Node node, Block label) => node is IfNode { Else: null, Then: [GotoNode jump] } && jump.Target == label;

    private static Expr AnyOf(List<IfNode> jumps, Expr last)
    {
        Expr condition = jumps[0].Cond;
        foreach (var jump in jumps.Skip(1)) condition = new BoolOr(condition, jump.Cond);
        return new BoolOr(condition, last);
    }

    private static Expr NoneOf(List<IfNode> jumps, Expr last)
    {
        Expr condition = Simplify.Fold(new BoolNot(jumps[0].Cond));
        foreach (var jump in jumps.Skip(1)) condition = new BoolAnd(condition, Simplify.Fold(new BoolNot(jump.Cond)));
        return new BoolAnd(condition, last);
    }
}
