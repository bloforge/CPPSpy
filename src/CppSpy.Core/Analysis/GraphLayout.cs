namespace CppSpy.Core.Analysis;

public sealed record LayoutNode(ulong Id, double X, double Y, double Width, double Height, int Layer);

public sealed record LayoutEdge(ulong From, ulong To, EdgeKind Kind, bool IsBack, int Lane);

public sealed record GraphLayoutResult(IReadOnlyList<LayoutNode> Nodes, IReadOnlyList<LayoutEdge> Edges, double Width, double Height);

public static class GraphLayout
{
    public static GraphLayoutResult Compute(
        IReadOnlyList<BasicBlock> blocks, Func<BasicBlock, (double Width, double Height)> measure,
        double hGap = 36, double vGap = 48)
    {
        if (blocks.Count == 0) return new GraphLayoutResult(Array.Empty<LayoutNode>(), Array.Empty<LayoutEdge>(), 0, 0);

        int blockCount = blocks.Count;
        var index = new Dictionary<ulong, int>();
        for (int i = 0; i < blockCount; i++) index[blocks[i].Start] = i;

        var successors = new List<(int To, EdgeKind Kind)>[blockCount];
        for (int i = 0; i < blockCount; i++)
        {
            successors[i] = new();
            foreach (var edge in blocks[i].Edges)
                if (index.TryGetValue(edge.Target, out int target)) successors[i].Add((target, edge.Kind));
        }

        var state = new int[blockCount];
        var backEdges = new HashSet<(int, int)>();
        var order = new List<int>();
        var post = new List<int>();
        for (int root = 0; root < blockCount; root++)
        {
            if (state[root] != 0) continue;
            var stack = new Stack<(int Node, int Next)>();
            stack.Push((root, 0));
            state[root] = 1;
            order.Add(root);
            while (stack.Count > 0)
            {
                var (current, childIndex) = stack.Pop();
                if (childIndex < successors[current].Count)
                {
                    stack.Push((current, childIndex + 1));
                    int child = successors[current][childIndex].To;
                    if (state[child] == 0)
                    {
                        state[child] = 1;
                        order.Add(child);
                        stack.Push((child, 0));
                    }
                    else if (state[child] == 1) backEdges.Add((current, child));
                }
                else
                {
                    state[current] = 2;
                    post.Add(current);
                }
            }
        }

        var layer = new int[blockCount];
        for (int k = post.Count - 1; k >= 0; k--)
        {
            int source = post[k];
            foreach (var (successor, _) in successors[source])
                if (!backEdges.Contains((source, successor)) && source != successor) layer[successor] = Math.Max(layer[successor], layer[source] + 1);
        }
        int layers = layer.Max() + 1;

        var discovery = new int[blockCount];
        for (int k = 0; k < order.Count; k++) discovery[order[k]] = k;
        var rows = Enumerable.Range(0, layers).Select(_ => new List<int>()).ToArray();
        foreach (int blockIndex in order) rows[layer[blockIndex]].Add(blockIndex);

        var predecessors = new List<int>[blockCount];
        for (int i = 0; i < blockCount; i++) predecessors[i] = new();
        for (int fromIndex = 0; fromIndex < blockCount; fromIndex++)
            foreach (var (toIndex, _) in successors[fromIndex])
                if (!backEdges.Contains((fromIndex, toIndex)) && fromIndex != toIndex) predecessors[toIndex].Add(fromIndex);

        List<int> Downstream(int nodeIndex)
        {
            var list = new List<int>();
            foreach (var (nextIndex, _) in successors[nodeIndex])
                if (layer[nextIndex] > layer[nodeIndex] && !backEdges.Contains((nodeIndex, nextIndex))) list.Add(nextIndex);
            return list;
        }

        var positions = new double[blockCount];
        void Reindex() { foreach (var row in rows) for (int i = 0; i < row.Count; i++) positions[row[i]] = i; }
        Reindex();
        for (int sweep = 0; sweep < 4; sweep++)
        {
            for (int l = 1; l < layers; l++) SortBy(rows[l], v => predecessors[v], positions, discovery);
            Reindex();
            for (int l = layers - 2; l >= 0; l--) SortBy(rows[l], Downstream, positions, discovery);
            Reindex();
        }

        var sizes = blocks.Select(measure).ToArray();
        double[] rowWidth = rows.Select(r => r.Sum(v => sizes[v].Width) + hGap * Math.Max(r.Count - 1, 0)).ToArray();
        double[] rowHeight = rows.Select(r => r.Count == 0 ? 0 : r.Max(v => sizes[v].Height)).ToArray();
        double totalWidth = rowWidth.Max();

        var nodes = new LayoutNode[blockCount];
        double y = 0;
        for (int l = 0; l < layers; l++)
        {
            double x = (totalWidth - rowWidth[l]) / 2;
            foreach (int rowBlock in rows[l])
            {
                nodes[rowBlock] = new LayoutNode(blocks[rowBlock].Start, x, y, sizes[rowBlock].Width, sizes[rowBlock].Height, l);
                x += sizes[rowBlock].Width + hGap;
            }
            y += rowHeight[l] + vGap;
        }

        var edges = new List<LayoutEdge>();
        int lane = 0;
        for (int sourceIndex = 0; sourceIndex < blockCount; sourceIndex++)
            foreach (var (targetIndex, kind) in successors[sourceIndex])
            {
                bool isBack = backEdges.Contains((sourceIndex, targetIndex)) || sourceIndex == targetIndex;
                bool outside = isBack || layer[targetIndex] - layer[sourceIndex] > 1;
                edges.Add(new LayoutEdge(blocks[sourceIndex].Start, blocks[targetIndex].Start, kind, isBack, outside ? lane++ : -1));
            }

        return new GraphLayoutResult(nodes, edges, totalWidth, Math.Max(y - vGap, 0));
    }

    private static void SortBy(List<int> row, Func<int, List<int>> neighbours, double[] positions, int[] discovery)
    {
        var key = row.ToDictionary(node => node, v =>
        {
            var adjacent = neighbours(v);
            return adjacent.Count == 0 ? positions[v] : adjacent.Average(u => positions[u]);
        });
        row.Sort((left, right) =>
        {
            int comparison = key[left].CompareTo(key[right]);
            return comparison != 0 ? comparison : discovery[left].CompareTo(discovery[right]);
        });
    }
}
