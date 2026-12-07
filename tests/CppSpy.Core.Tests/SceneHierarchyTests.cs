using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class SceneHierarchyTests
{
    private static byte[] GameObject(string name) => new Writer().I32(0).I32(0).Prefixed(name).ToArray();

    private static byte[] Transform(long gameObject, long father, params long[] children)
    {
        var writer = new Writer().I32(0).I64(gameObject).Zeros(40).I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(4, false), (1, false)], objects)).Value!;

    private static string Shape(IEnumerable<HierarchyNode> nodes) =>
        string.Join(",", nodes.Select(node => node.Name + (node.Children.Count == 0 ? string.Empty : "(" + Shape(node.Children) + ")")));

    [Fact]
    public void BuildsTreeInChildOrder()
    {
        var file = Open(
            (10, 1, GameObject("Root")),
            (11, 1, GameObject("Arm")),
            (12, 1, GameObject("Hand")),
            (13, 1, GameObject("Leg")),
            (1, 0, Transform(10, 0, 2, 3)),
            (2, 0, Transform(11, 1, 4)),
            (3, 0, Transform(13, 1)),
            (4, 0, Transform(12, 2)));

        Assert.Equal("Root(Arm(Hand),Leg)", Shape(SceneHierarchy.Build(file)));
    }

    [Fact]
    public void TextExportIndentsEachLevelWithPathIds()
    {
        var file = Open(
            (10, 1, GameObject("Root")),
            (11, 1, GameObject("Arm")),
            (12, 1, GameObject("Hand")),
            (13, 1, GameObject("Leg")),
            (1, 0, Transform(10, 0, 2, 3)),
            (2, 0, Transform(11, 1, 4)),
            (3, 0, Transform(13, 1)),
            (4, 0, Transform(12, 2)));

        Assert.Equal("Root [1]\n  Arm [2]\n    Hand [4]\n  Leg [3]\n", SceneHierarchy.ToText(SceneHierarchy.Build(file)));
    }

    [Fact]
    public void MissingFatherMakesARootAndMissingGameObjectIsNamed()
    {
        var file = Open(
            (14, 1, GameObject("Orphan")),
            (5, 0, Transform(14, 99)),
            (6, 0, Transform(77, 0)));

        var roots = SceneHierarchy.Build(file);

        Assert.Equal("Orphan,missing game object 77", Shape(roots));
        Assert.Equal(5, roots[0].PathId);
    }

    [Fact]
    public void TransformsThatOnlyPointAtEachOtherAreNotShown()
    {
        var file = Open(
            (10, 1, GameObject("A")),
            (11, 1, GameObject("B")),
            (1, 0, Transform(10, 2, 2)),
            (2, 0, Transform(11, 1, 1)));

        Assert.Empty(SceneHierarchy.Build(file));
    }

    [Fact]
    public void CycleBelowARootIsShownOnce()
    {
        var file = Open(
            (10, 1, GameObject("Root")),
            (11, 1, GameObject("Hand")),
            (3, 0, Transform(10, 0, 4)),
            (4, 0, Transform(11, 3, 3)));

        Assert.Equal("Root(Hand)", Shape(SceneHierarchy.Build(file)));
    }

    [Fact]
    public void FileWithoutTransformsHasNoRoots()
    {
        var file = Open((10, 1, GameObject("Lonely")));

        Assert.Empty(SceneHierarchy.Build(file));
    }

    [Fact]
    public void CancelledBuildThrows()
    {
        var file = Open((10, 1, GameObject("Root")), (1, 0, Transform(10, 0)));
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() => SceneHierarchy.Build(file, source.Token));
    }
}
