using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class GltfSceneRootsTests
{
    private static byte[] GameObject(string name, long transform) =>
        new Writer().I32(1).I32(0).I64(transform).I32(0).Prefixed(name).ToArray();

    private static byte[] Transform(long gameObject, long father, params long[] children)
    {
        var writer = new Writer().I32(0).I64(gameObject).Zeros(40).I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    [Fact]
    public void OnlyTransformsWithoutAFatherGiveSceneRoots()
    {
        var file = SerializedFile.Open(BuildSerialized(17, [(4, false), (1, false)],
            [
                (10, 1, GameObject("Level", 1)),
                (11, 1, GameObject("Child", 2)),
                (12, 1, GameObject("Other", 3)),
                (1, 0, Transform(10, 0, 2)),
                (2, 0, Transform(11, 1)),
                (3, 0, Transform(12, 0)),
            ])).Value!;

        var roots = GltfSceneRoots.Of(file, "level1");

        Assert.Equal(new[] { "Level", "Other" }, roots.Select(row => row.Name));
        Assert.All(roots, row => Assert.Equal("GameObject", row.TypeName));
        Assert.Equal(new long[] { 10, 12 }, roots.Select(row => row.Object.PathId));
    }
}
