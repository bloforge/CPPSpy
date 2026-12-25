using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class NodeFilterTests
{
    private static ExplorerNode Leaf(string title, string? detail = null) => new() { Kind = NodeKind.Export, Title = title, Detail = detail, Tag = title };

    private static ExplorerNode Group(string title, params ExplorerNode[] children) => new() { Kind = NodeKind.Group, Title = title, Loader = () => children };

    [Fact]
    public void FindsLeavesInsideGroups()
    {
        var roots = new[] { Group("Exports", Leaf("il2cpp_init"), Leaf("JNI_OnLoad")), Group("Imports", Leaf("malloc")) };
        var hits = NodeFilter.Leaves(roots, "init", 10);
        Assert.Equal(["il2cpp_init"], hits.Select(n => n.Title));
    }

    [Fact]
    public void MatchesDetailText()
    {
        var roots = new[] { Group("Imports", Leaf("open", "libc.so"), Leaf("sin", "libm.so")) };
        Assert.Equal(["sin"], NodeFilter.Leaves(roots, "LIBM", 10).Select(n => n.Title));
    }

    [Fact]
    public void SkipsGroupsWithoutTags()
    {
        var roots = new[] { Group("Exports", Leaf("other")) };
        Assert.Empty(NodeFilter.Leaves(roots, "exports", 10));
    }

    [Fact]
    public void KeepsTreeOrderAndStopsAtLimit()
    {
        var roots = new[] { Group("A", Leaf("x1"), Group("B", Leaf("x2")), Leaf("x3")), Leaf("x4") };
        Assert.Equal(["x1", "x2"], NodeFilter.Leaves(roots, "x", 2).Select(n => n.Title));
    }

    [Fact]
    public void EmptyQueryReturnsNothing()
    {
        Assert.Empty(NodeFilter.Leaves([Leaf("a")], "  ", 10));
    }
}
