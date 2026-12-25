using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class ShareResultsTests
{
    private static List<ExplorerNode> Nodes(string prefix, int count) =>
        Enumerable.Range(0, count).Select(i => new ExplorerNode { Kind = NodeKind.String, Title = prefix + i }).ToList();

    [Fact]
    public void FirstListFillsRoomTheSecondDoesNotUse()
    {
        var shared = ExplorerBuilder.Share(Nodes("a", 20), Nodes("b", 2), 10);
        Assert.Equal(8, shared.Count(n => n.Title.StartsWith('a')));
        Assert.Equal(2, shared.Count(n => n.Title.StartsWith('b')));
    }

    [Fact]
    public void BothFullSplitEvenly()
    {
        var shared = ExplorerBuilder.Share(Nodes("a", 20), Nodes("b", 20), 10);
        Assert.Equal(5, shared.Count(n => n.Title.StartsWith('a')));
        Assert.Equal(5, shared.Count(n => n.Title.StartsWith('b')));
    }

    [Fact]
    public void SecondListFillsRoomTheFirstDoesNotUse()
    {
        var shared = ExplorerBuilder.Share(Nodes("a", 1), Nodes("b", 20), 10);
        Assert.Equal(["a0", "b0", "b1", "b2", "b3", "b4", "b5", "b6", "b7", "b8"], shared.Select(n => n.Title));
    }

    [Fact]
    public void FewResultsKeepEverything()
    {
        Assert.Equal(5, ExplorerBuilder.Share(Nodes("a", 2), Nodes("b", 3), 10).Count);
    }
}
