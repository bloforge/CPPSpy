using System.Text;

namespace CppSpy.Core.Analysis;

public sealed record CallGraphNode(ulong Addr, string Name, int Depth);

public sealed record CallGraphEdge(ulong Caller, ulong Callee);

public sealed record CallGraphResult(IReadOnlyList<CallGraphNode> Nodes, IReadOnlyList<CallGraphEdge> Edges);

public static class CallGraphBuilder
{
    public static CallGraphResult Build(BinaryImage image, Function root, int depth = 2, int maxNodes = 300)
    {
        var nodes = new Dictionary<ulong, CallGraphNode> { [root.Addr] = new CallGraphNode(root.Addr, root.DisplayName, 0) };
        var edges = new HashSet<CallGraphEdge>();

        Expand(image, new[] { root.Addr }, depth, maxNodes, nodes, edges, forward: true);
        Expand(image, new[] { root.Addr }, depth, maxNodes, nodes, edges, forward: false);

        return new CallGraphResult(nodes.Values.OrderBy(n => n.Depth).ThenBy(n => n.Addr).ToList(), edges.ToList());
    }

    private static void Expand(BinaryImage image, IReadOnlyList<ulong> frontier, int depth, int maxNodes,
        Dictionary<ulong, CallGraphNode> nodes, HashSet<CallGraphEdge> edges, bool forward)
    {
        for (int level = 1; level <= depth && nodes.Count < maxNodes; level++)
        {
            var next = new List<ulong>();
            foreach (ulong address in frontier)
            {
                foreach (ulong other in forward ? Callees(image, address) : Callers(image, address))
                {
                    edges.Add(forward ? new CallGraphEdge(address, other) : new CallGraphEdge(other, address));
                    if (nodes.ContainsKey(other) || nodes.Count >= maxNodes) continue;
                    string name = image.FunctionAt(other)?.DisplayName ?? CppSpy.Core.Naming.NativeNames.Unnamed(other);
                    nodes[other] = new CallGraphNode(other, name, forward ? level : -level);
                    next.Add(other);
                }
            }
            frontier = next;
        }
    }

    private static IEnumerable<ulong> Callees(BinaryImage image, ulong address)
    {
        if (image.FunctionAt(address) is not { } function) yield break;
        var seen = new HashSet<ulong>();
        foreach (var xref in image.XRefs.FromRange(function.Addr, function.End))
        {
            if (xref.Kind != XRefKind.Call) continue;
            ulong callee = image.FunctionAt(xref.Dst)?.Addr ?? xref.Dst;
            if (seen.Add(callee)) yield return callee;
        }
    }

    private static IEnumerable<ulong> Callers(BinaryImage image, ulong address)
    {
        var seen = new HashSet<ulong>();
        foreach (var xref in image.XRefs.To(address))
        {
            if (xref.Kind != XRefKind.Call) continue;
            ulong caller = image.FunctionAt(xref.Src)?.Addr ?? xref.Src;
            if (seen.Add(caller)) yield return caller;
        }
    }

    public static string ToDot(CallGraphResult result, ulong root)
    {
        var builder = new StringBuilder();
        builder.AppendLine("digraph CallGraph {");
        builder.AppendLine("  rankdir=LR; node [shape=box, fontname=\"Consolas\", fontsize=10];");
        foreach (var node in result.Nodes)
            builder.AppendLine($"  n{node.Addr:X} [label=\"{Escape(node.Name)}\"{(node.Addr == root ? ", style=filled, fillcolor=\"#ffd966\"" : "")}];");
        foreach (var edge in result.Edges)
            builder.AppendLine($"  n{edge.Caller:X} -> n{edge.Callee:X};");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
