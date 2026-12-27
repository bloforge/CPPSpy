using CppSpy.Core.Packages;

namespace CppSpy.Core.Explorer;

public static class NodeFilter
{
    public static IReadOnlyList<ExplorerNode> Leaves(IEnumerable<ExplorerNode> roots, string query, int limit)
    {
        query = query.Trim();
        var results = new List<ExplorerNode>();
        if (query.Length == 0 || limit <= 0) return results;
        var pending = new Stack<ExplorerNode>(roots.Reverse());
        while (pending.Count > 0 && results.Count < limit)
        {
            var node = pending.Pop();
            if (node.Tag is not null && Matches(node, query)) results.Add(node);
            if (!node.HasChildren) continue;
            var children = node.LoadChildren();
            for (int i = children.Count - 1; i >= 0; i--) pending.Push(children[i]);
        }
        return results;
    }

    private static bool Matches(ExplorerNode node, string query) =>
        node.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || node.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
        node.Tag is PackageFile file && file.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        NodeAddress.Of(node.Tag, null) is { } address && ExplorerBuilder.AddressMatches(address, query);
}
