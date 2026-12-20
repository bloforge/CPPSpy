namespace CppSpy.Core.Decompiler;

public sealed class Cfg
{
    private readonly IrFunction _fn;
    public List<Block> Rpo { get; } = new();
    public Dictionary<Block, List<Block>> DomChildren { get; } = new();
    public Dictionary<Block, HashSet<Block>> Frontier { get; } = new();

    public List<(Block Tail, Block Header)> BackEdges { get; } = new();

    public Cfg(IrFunction function)
    {
        _fn = function;
        Recompute();
    }

    public void Recompute()
    {
        foreach (var block in _fn.Blocks) { block.Preds.Clear(); block.Succs.Clear(); block.IDom = null; block.Rpo = -1; }
        foreach (var sourceBlock in _fn.Blocks)
        {
            foreach (var successor in SuccessorsOf(sourceBlock))
            {
                if (!sourceBlock.Succs.Contains(successor)) sourceBlock.Succs.Add(successor);
                if (!successor.Preds.Contains(sourceBlock)) successor.Preds.Add(sourceBlock);
            }
        }

        Rpo.Clear();
        var seen = new HashSet<Block>();
        var post = new List<Block>();

        var stack = new Stack<(Block B, int Next)>();
        stack.Push((_fn.Entry, 0));
        seen.Add(_fn.Entry);
        while (stack.Count > 0)
        {
            DecompileBudget.Check();
            var (currentBlock, i) = stack.Pop();
            if (i < currentBlock.Succs.Count)
            {
                stack.Push((currentBlock, i + 1));
                var nextBlock = currentBlock.Succs[i];
                if (seen.Add(nextBlock)) stack.Push((nextBlock, 0));
            }
            else post.Add(currentBlock);
        }
        for (int i = post.Count - 1; i >= 0; i--) Rpo.Add(post[i]);
        for (int i = 0; i < Rpo.Count; i++) Rpo[i].Rpo = i;

        _fn.Entry.IDom = _fn.Entry;
        bool changed = true;
        while (changed)
        {
            DecompileBudget.CheckNow();
            changed = false;
            foreach (var rpoBlock in Rpo)
            {
                if (rpoBlock == _fn.Entry) continue;
                Block? idom = null;
                foreach (var predecessor in rpoBlock.Preds)
                {
                    if (predecessor.IDom is null || predecessor.Rpo < 0) continue;
                    idom = idom is null ? predecessor : Intersect(predecessor, idom);
                }
                if (idom is not null && rpoBlock.IDom != idom) { rpoBlock.IDom = idom; changed = true; }
            }
        }

        DomChildren.Clear();
        foreach (var domBlock in Rpo) DomChildren[domBlock] = new List<Block>();
        foreach (var childBlock in Rpo)
            if (childBlock != _fn.Entry && childBlock.IDom is { } dominator) DomChildren[dominator].Add(childBlock);

        Frontier.Clear();
        foreach (var frontierBlock in Rpo) Frontier[frontierBlock] = new HashSet<Block>();
        foreach (var joinBlock in Rpo)
        {
            if (joinBlock.Preds.Count < 2) continue;
            foreach (var incoming in joinBlock.Preds)
            {
                if (incoming.Rpo < 0) continue;
                var runner = incoming;
                while (runner != joinBlock.IDom && runner is not null)
                {
                    Frontier[runner].Add(joinBlock);
                    if (runner == _fn.Entry) break;
                    runner = runner.IDom!;
                }
            }
        }

        BackEdges.Clear();
        foreach (var loopBlock in Rpo)
            foreach (var successorBlock in loopBlock.Succs)
                if (Dominates(successorBlock, loopBlock)) BackEdges.Add((loopBlock, successorBlock));
    }

    public static IEnumerable<Block> SuccessorsOf(Block block)
    {
        var normal = NormalSuccessorsOf(block);
        return block.Unwind is { } pad && !normal.Contains(pad) ? normal.Append(pad) : normal;
    }

    public static bool IsUnwindOnly(Block from, Block to) => from.Unwind == to && !NormalSuccessorsOf(from).Contains(to);

    public static IEnumerable<Block> NormalSuccessorsOf(Block block) => block.Term switch
    {
        Jump jump => new[] { jump.Target },
        CondJump conditionalJump => conditionalJump.IfTrue == conditionalJump.IfFalse ? new[] { conditionalJump.IfTrue } : new[] { conditionalJump.IfTrue, conditionalJump.IfFalse },
        SwitchJump switchJump => switchJump.Cases.Append(switchJump.Default).Distinct(),
        _ => Array.Empty<Block>(),
    };

    public Block CommonDominator(IEnumerable<Block> blocks) => blocks.Aggregate(Intersect);

    private static Block Intersect(Block left, Block right)
    {
        while (left != right)
        {
            while (left.Rpo > right.Rpo) left = left.IDom!;
            while (right.Rpo > left.Rpo) right = right.IDom!;
        }
        return left;
    }

    public bool Dominates(Block dominator, Block block)
    {
        var current = block;
        while (true)
        {
            if (current == dominator) return true;
            if (current == _fn.Entry || current.IDom is null || current.IDom == current) return false;
            current = current.IDom;
        }
    }

    public HashSet<Block> LoopBody(Block tail, Block header)
    {
        var body = new HashSet<Block> { header };
        var work = new Stack<Block>();
        if (body.Add(tail)) work.Push(tail);
        while (work.Count > 0)
        {
            DecompileBudget.Check();
            var block = work.Pop();
            foreach (var predecessor in block.Preds)
                if (predecessor.Rpo >= 0 && body.Add(predecessor)) work.Push(predecessor);
        }
        return body;
    }

    public Dictionary<Block, HashSet<Block>> Loops()
    {
        var loops = new Dictionary<Block, HashSet<Block>>();
        foreach (var (tail, header) in BackEdges)
        {
            var body = LoopBody(tail, header);
            if (loops.TryGetValue(header, out var existing)) existing.UnionWith(body);
            else loops[header] = body;
        }
        return loops;
    }

    public Dictionary<Block, Block?> PostDominators()
    {
        var exits = Rpo.Where(b => !NormalSuccessorsOf(b).Any()).ToList();
        var order = new List<Block>();
        var seen = new HashSet<Block>();
        var stack = new Stack<(Block B, int Next)>();
        var post = new List<Block>();
        foreach (var exit in exits)
        {
            if (!seen.Add(exit)) continue;
            stack.Push((exit, 0));
            while (stack.Count > 0)
            {
                DecompileBudget.Check();
                var (block, i) = stack.Pop();
                if (i < block.Preds.Count)
                {
                    stack.Push((block, i + 1));
                    var predecessor = block.Preds[i];
                    if (predecessor.Rpo >= 0 && !IsUnwindOnly(predecessor, block) && seen.Add(predecessor)) stack.Push((predecessor, 0));
                }
                else post.Add(block);
            }
        }
        for (int i = post.Count - 1; i >= 0; i--) order.Add(post[i]);
        var number = new Dictionary<Block, int>();
        for (int i = 0; i < order.Count; i++) number[order[i]] = i;

        var ipdom = new Dictionary<Block, Block?>();
        foreach (var exitBlock in exits) ipdom[exitBlock] = null;
        bool changed = true;
        while (changed)
        {
            DecompileBudget.CheckNow();
            changed = false;
            foreach (var orderBlock in order)
            {
                if (exits.Contains(orderBlock)) continue;
                Block? candidate = null;
                bool first = true;
                foreach (var successor in NormalSuccessorsOf(orderBlock))
                {
                    if (!ipdom.ContainsKey(successor) && !exits.Contains(successor)) continue;
                    if (first) { candidate = successor; first = false; }
                    else candidate = IntersectPost(candidate, successor, ipdom, number);
                }
                if (first) continue;
                if (!ipdom.TryGetValue(orderBlock, out var previous) || previous != candidate) { ipdom[orderBlock] = candidate; changed = true; }
            }
        }
        return ipdom;
    }

    private static Block? IntersectPost(Block? left, Block? right, Dictionary<Block, Block?> ipdom, Dictionary<Block, int> number)
    {
        while (left != right)
        {
            if (left is null || right is null) return null;
            while (left is not null && right is not null && number[left] > number[right]) left = ipdom.GetValueOrDefault(left);
            while (left is not null && right is not null && number[right] > number[left]) right = ipdom.GetValueOrDefault(right);
            if (left is null || right is null) return null;
        }
        return left;
    }
}
