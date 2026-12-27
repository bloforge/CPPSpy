using CppSpy.Core.Explorer;
using CppSpy.Core.Packages;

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
    public void MatchesAddressWithHexPrefix()
    {
        var text = new ExplorerNode { Kind = NodeKind.Section, Title = ".text", Detail = "00011000  2000  AX", Tag = new Section(".text", 0x11000, 0, 0x2000, "PROGBITS", "AX") };
        var data = new ExplorerNode { Kind = NodeKind.Section, Title = ".data", Detail = "00020000  100  WA", Tag = new Section(".data", 0x20000, 0, 0x100, "PROGBITS", "WA") };
        Assert.Equal([".text"], NodeFilter.Leaves([Group("Sections", text, data)], "0x11000", 10).Select(n => n.Title));
    }

    [Fact]
    public void MatchesPackageFilePath()
    {
        var roots = PackageNodes.Group([new PackageFile("assets/bin/Data/data.unity3d", 10), new PackageFile("res/icon.png", 5)]);
        Assert.Equal(["data.unity3d"], NodeFilter.Leaves([roots], "bin/data", 10).Select(n => n.Title));
    }

    [Fact]
    public void EmptyQueryReturnsNothing()
    {
        Assert.Empty(NodeFilter.Leaves([Leaf("a")], "  ", 10));
    }
}
