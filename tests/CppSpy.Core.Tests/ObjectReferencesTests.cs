using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class ObjectReferencesTests
{
    private static byte[] GameObject(params (int FileId, long PathId)[] components)
    {
        var writer = new Writer().I32(components.Length);
        foreach (var (fileId, pathId) in components) writer.I32(fileId).I64(pathId);
        return writer.I32(0).Prefixed("Player").ToArray();
    }

    private static byte[] Transform(long gameObject, long father, params long[] children)
    {
        var writer = new Writer().I32(0).I64(gameObject).Zeros(40).I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    private static byte[] MonoBehaviour(long gameObject) => new Writer().I32(0).I64(gameObject).Byte(1).Pad4().ToArray();

    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(4, false), (1, false), (114, true)], objects)).Value!;

    private static IEnumerable<long> Referrers(SerializedFile file, long pathId) =>
        ObjectReferences.Referrers(file, pathId).Select(obj => obj.PathId);

    [Fact]
    public void FindsTheGameObjectComponentsAndTransformThatPointAtAnObject()
    {
        var file = Open(
            (10, 1, GameObject((0, 11), (0, 12))),
            (11, 2, MonoBehaviour(10)),
            (12, 0, Transform(10, 0)));

        Assert.Equal(new[] { 11L, 12L }, Referrers(file, 10));
        Assert.Equal(new[] { 10L }, Referrers(file, 11));
        Assert.Equal(new[] { 10L }, Referrers(file, 12));
    }

    [Fact]
    public void FindsTransformsThatListAChildOrFather()
    {
        var file = Open(
            (1, 0, Transform(10, 0, 2)),
            (2, 0, Transform(11, 1)));

        Assert.Equal(new[] { 1L }, Referrers(file, 2));
        Assert.Equal(new[] { 2L }, Referrers(file, 1));
        Assert.Empty(Referrers(file, 99));
    }

    [Fact]
    public void PointersToOtherFilesAreNotReferences()
    {
        var file = Open(
            (10, 1, GameObject((1, 12))),
            (12, 0, Transform(10, 0)));

        Assert.Empty(Referrers(file, 12));
    }

    [Fact]
    public void DamagedComponentListIsIgnored()
    {
        var file = Open(
            (10, 1, new Writer().I32(0x10000000).ToArray()),
            (11, 2, MonoBehaviour(10)));

        Assert.Equal(new[] { 11L }, Referrers(file, 10));
        Assert.Empty(Referrers(file, 11));
    }

    [Fact]
    public void CancelledScanThrows()
    {
        var file = Open((10, 1, GameObject((0, 11))), (11, 2, MonoBehaviour(10)));
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(() => ObjectReferences.Referrers(file, 10, source.Token));
    }
}
