using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class CallGraphBuilderTests
{
    private static Func<ulong, IEnumerable<ulong>> Edges(params (ulong From, ulong To)[] pairs) =>
        address => pairs.Where(p => p.From == address).Select(p => p.To);

    private static string Name(ulong address) => $"f{address:X}";

    private static List<(ulong Addr, string Name, int Depth)> Nodes(CallGraphResult result) =>
        result.Nodes.Select(n => (n.Addr, n.Name, n.Depth)).ToList();

    private static List<(ulong Caller, ulong Callee)> Pairs(CallGraphResult result) =>
        result.Edges.Select(e => (e.Caller, e.Callee)).OrderBy(e => e.Caller).ThenBy(e => e.Callee).ToList();

    [Fact]
    public void WalkFollowsCallersAndCalleesWithinDepth()
    {
        var result = CallGraphBuilder.Walk(0x100, "root", 2, 300,
            Edges((0x100, 0x200), (0x100, 0x300), (0x200, 0x400)),
            Edges((0x100, 0x50)),
            Name);

        Assert.Equal(new (ulong, string, int)[]
        {
            (0x50, "f50", -1),
            (0x100, "root", 0),
            (0x200, "f200", 1),
            (0x300, "f300", 1),
            (0x400, "f400", 2),
        }, Nodes(result));
        Assert.Equal(new (ulong, ulong)[] { (0x50, 0x100), (0x100, 0x200), (0x100, 0x300), (0x200, 0x400) }, Pairs(result));
    }

    [Fact]
    public void WalkStopsAtTheDepthLimit()
    {
        var result = CallGraphBuilder.Walk(0x100, "root", 1, 300,
            Edges((0x100, 0x200), (0x200, 0x400)),
            Edges(),
            Name);

        Assert.Equal(new (ulong, string, int)[] { (0x100, "root", 0), (0x200, "f200", 1) }, Nodes(result));
        Assert.Equal(new (ulong, ulong)[] { (0x100, 0x200) }, Pairs(result));
    }

    [Fact]
    public void WalkDropsEdgesToNodesThatTheLimitLeftOut()
    {
        var result = CallGraphBuilder.Walk(0x100, "root", 2, 4,
            Edges((0x100, 0x200), (0x100, 0x300), (0x200, 0x400), (0x300, 0x500)),
            Edges(),
            Name);

        Assert.Equal(new (ulong, string, int)[]
        {
            (0x100, "root", 0),
            (0x200, "f200", 1),
            (0x300, "f300", 1),
            (0x400, "f400", 2),
        }, Nodes(result));
        Assert.Equal(new (ulong, ulong)[] { (0x100, 0x200), (0x100, 0x300), (0x200, 0x400) }, Pairs(result));
    }

    [Fact]
    public void WalkKeepsCycleEdgesBetweenListedNodes()
    {
        var result = CallGraphBuilder.Walk(0x100, "root", 3, 300,
            Edges((0x100, 0x200), (0x200, 0x100)),
            Edges(),
            Name);

        Assert.Equal(new (ulong, string, int)[] { (0x100, "root", 0), (0x200, "f200", 1) }, Nodes(result));
        Assert.Equal(new (ulong, ulong)[] { (0x100, 0x200), (0x200, 0x100) }, Pairs(result));
    }

    [Fact]
    public void ToDotWritesNodesEdgesAndEscapesNames()
    {
        var result = new CallGraphResult(
            new[] { new CallGraphNode(0x100, "root", 0), new CallGraphNode(0x200, "a\"b\\c", 1) },
            new[] { new CallGraphEdge(0x100, 0x200) });

        string dot = CallGraphBuilder.ToDot(result, 0x100).ReplaceLineEndings("\n");

        Assert.Equal(
            "digraph CallGraph {\n" +
            "  rankdir=LR; node [shape=box, fontname=\"Consolas\", fontsize=10];\n" +
            "  n100 [label=\"root\", style=filled, fillcolor=\"#ffd966\"];\n" +
            "  n200 [label=\"a\\\"b\\\\c\"];\n" +
            "  n100 -> n200;\n" +
            "}\n",
            dot);
    }
}
