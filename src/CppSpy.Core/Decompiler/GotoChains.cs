namespace CppSpy.Core.Decompiler;

internal static class GotoChains
{
    public static void Collapse(List<Node> root)
    {
        var after = new Dictionary<Block, Node>();
        NodeTree.EachList(root, list =>
        {
            for (int i = 0; i + 1 < list.Count; i++)
                if (list[i] is LabelNode label && list[i + 1] is GotoNode or ReturnNode { Value: null }) after[label.Target] = list[i + 1];
        });
        if (after.Count == 0) return;
        NodeTree.EachList(root, list =>
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] is GotoNode jump && Final(jump.Target, after) is { } final) list[i] = final;
        });
    }

    private static Node? Final(Block target, Dictionary<Block, Node> after)
    {
        Node? last = null;
        var seen = new HashSet<Block>();
        while (seen.Add(target) && after.TryGetValue(target, out var next))
        {
            last = next;
            if (next is not GotoNode jump) break;
            target = jump.Target;
        }
        return last switch
        {
            GotoNode jump => new GotoNode(jump.Target),
            ReturnNode => new ReturnNode(null),
            _ => null,
        };
    }
}
