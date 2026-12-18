using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetComparisonTests
{
    private static readonly byte[] Same = new Writer().Prefixed("dup").I32(3).Raw(Bytes("abc")).Pad4().ToArray();
    private static readonly byte[] Other = new Writer().Prefixed("other").I32(5).Raw(Bytes("hello")).Pad4().ToArray();
    private static readonly byte[] Edited = new Writer().Prefixed("other").I32(5).Raw(Bytes("world")).Pad4().ToArray();
    private static readonly byte[] Longer = new Writer().Prefixed("other").I32(5).Raw(Bytes("hello there")).Pad4().ToArray();

    private static AssetCatalog Catalog(byte[][] objects) =>
        AssetCatalog.Load([("assets/bin/Data/level0", BuildSerialized(17, [(49, false)], objects.Select((bytes, i) => ((long)(i + 1), 0, bytes)).ToArray()))]);

    private static AssetDiffLine Find(IReadOnlyList<AssetDiffLine> lines, string name, AssetDiffStatus status) =>
        Assert.Single(lines, line => line.Name == name && line.Status == status);

    [Fact]
    public void IdenticalObjectsAreSame()
    {
        var lines = AssetComparison.Compare(Catalog([Same, Other]).Rows, Catalog([Same, Other]).Rows, CancellationToken.None);

        Assert.All(lines, line => Assert.Equal(AssetDiffStatus.Same, line.Status));
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void SameSizeWithDifferentBytesIsChanged()
    {
        var lines = AssetComparison.Compare(Catalog([Same, Other]).Rows, Catalog([Same, Edited]).Rows, CancellationToken.None);

        var changed = Find(lines, "other", AssetDiffStatus.Changed);
        Assert.Equal(Other.Length, changed.LeftSize);
        Assert.Equal(Edited.Length, changed.RightSize);
        Assert.Equal(1, lines.Count(line => line.Status == AssetDiffStatus.Same));
    }

    [Fact]
    public void DifferentSizeIsChangedWithoutComparingBytes()
    {
        var lines = AssetComparison.Compare(Catalog([Other]).Rows, Catalog([Longer]).Rows, CancellationToken.None);

        var changed = Assert.Single(lines);
        Assert.Equal(AssetDiffStatus.Changed, changed.Status);
        Assert.Equal(Other.Length, changed.LeftSize);
        Assert.Equal(Longer.Length, changed.RightSize);
    }

    [Fact]
    public void NewAndMissingObjectsAreAddedAndRemoved()
    {
        var lines = AssetComparison.Compare(Catalog([Same]).Rows, Catalog([Other]).Rows, CancellationToken.None);

        Assert.Equal(2, lines.Count);
        var removed = Find(lines, "dup", AssetDiffStatus.Removed);
        Assert.Equal(Same.Length, removed.LeftSize);
        Assert.Null(removed.RightPathId);
        var added = Find(lines, "other", AssetDiffStatus.Added);
        Assert.Equal(Other.Length, added.RightSize);
        Assert.Null(added.LeftPathId);
    }

    [Fact]
    public void LinesListChangesBeforeUnchangedOnes()
    {
        var lines = AssetComparison.Compare(Catalog([Same, Other]).Rows, Catalog([Same, Edited]).Rows, CancellationToken.None);

        Assert.Equal(AssetDiffStatus.Changed, lines[0].Status);
        Assert.Equal(AssetDiffStatus.Same, lines[1].Status);
    }

    [Fact]
    public void MatcherPairsRepeatedNamesByOrder()
    {
        var left = new List<AssetMatcher.Item> { new("T", "dup", "a", 1, 4), new("T", "dup", "a", 2, 4) };
        var right = new List<AssetMatcher.Item> { new("T", "dup", "b", 9, 4) };

        var pairs = AssetMatcher.Match(left, right, (_, _) => true, CancellationToken.None);

        Assert.Equal(2, pairs.Count);
        Assert.Contains(pairs, pair => pair.Status == AssetDiffStatus.Same && pair.Left == 0 && pair.Right == 0);
        Assert.Contains(pairs, pair => pair.Status == AssetDiffStatus.Removed && pair.Left == 1);
    }

    [Fact]
    public void MatcherKeepsTypesSeparate()
    {
        var left = new List<AssetMatcher.Item> { new("Texture2D", "x", "a", 1, 4) };
        var right = new List<AssetMatcher.Item> { new("Sprite", "x", "a", 1, 4) };

        var pairs = AssetMatcher.Match(left, right, (_, _) => true, CancellationToken.None);

        Assert.Equal([AssetDiffStatus.Added, AssetDiffStatus.Removed], pairs.Select(pair => pair.Status).OrderBy(status => status).ToArray());
    }

    [Fact]
    public void MatcherStopsWhenCancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var left = new List<AssetMatcher.Item> { new("T", "a", "a", 1, 4) };

        Assert.Throws<OperationCanceledException>(() => AssetMatcher.Match(left, [], (_, _) => true, source.Token));
    }
}
