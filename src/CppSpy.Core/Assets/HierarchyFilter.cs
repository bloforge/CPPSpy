namespace CppSpy.Core.Assets;

public static class HierarchyFilter
{
    public static IReadOnlyList<HierarchyNode> Prune(IReadOnlyList<HierarchyNode> roots, string query, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return roots;
        var kept = new List<HierarchyNode>();
        foreach (var root in roots)
        {
            token.ThrowIfCancellationRequested();
            if (Keep(root, query.Trim(), token) is { } node) kept.Add(node);
        }
        return kept;
    }

    public static IReadOnlyList<long> PathTo(IReadOnlyList<HierarchyNode> roots, long pathId)
    {
        foreach (var root in roots)
        {
            var path = new List<long>();
            if (Find(root, pathId, path)) return path;
        }
        return [];
    }

    private static HierarchyNode? Keep(HierarchyNode node, string query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var children = new List<HierarchyNode>();
        foreach (var child in node.Children)
        {
            if (Keep(child, query, token) is { } kept) children.Add(kept);
        }
        bool matches = node.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
        if (!matches && children.Count == 0) return null;
        return new HierarchyNode(node.PathId, node.Name, children);
    }

    private static bool Find(HierarchyNode node, long pathId, List<long> path)
    {
        path.Add(node.PathId);
        if (node.PathId == pathId) return true;
        foreach (var child in node.Children)
        {
            if (Find(child, pathId, path)) return true;
        }
        path.RemoveAt(path.Count - 1);
        return false;
    }
}
