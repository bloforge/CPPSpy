using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class HierarchyFilterTests
{
    private static HierarchyNode Node(long pathId, string name, params HierarchyNode[] children) => new(pathId, name, children);

    private static string Shape(IEnumerable<HierarchyNode> nodes) =>
        string.Join(",", nodes.Select(node => node.Name + (node.Children.Count == 0 ? string.Empty : "(" + Shape(node.Children) + ")")));

    private static readonly IReadOnlyList<HierarchyNode> Tree =
    [
        Node(1, "Root", Node(2, "Player", Node(3, "Weapon Slot"), Node(4, "Camera")), Node(5, "Enemy", Node(6, "Weapon Spawn"))),
        Node(7, "Lights"),
    ];

    [Fact]
    public void EmptyQueryKeepsEverything()
    {
        Assert.Same(Tree, HierarchyFilter.Prune(Tree, "  "));
    }

    [Fact]
    public void KeepsTheAncestorsOfEveryMatch()
    {
        Assert.Equal("Root(Player(Weapon Slot),Enemy(Weapon Spawn))", Shape(HierarchyFilter.Prune(Tree, "weapon")));
    }

    [Fact]
    public void MatchingIgnoresCase()
    {
        Assert.Equal("Root(Player(Camera))", Shape(HierarchyFilter.Prune(Tree, "CAMERA")));
    }

    [Fact]
    public void NoMatchGivesNoRoots()
    {
        Assert.Empty(HierarchyFilter.Prune(Tree, "missing"));
    }

    [Fact]
    public void PathToReturnsEveryPathIdFromTheRoot()
    {
        Assert.Equal([1L, 5L, 6L], HierarchyFilter.PathTo(Tree, 6));
    }

    [Fact]
    public void PathToAnUnknownObjectIsEmpty()
    {
        Assert.Empty(HierarchyFilter.PathTo(Tree, 99));
    }
}
