using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class GltfTreeBuilderTests
{
    private const int TransformType = 0;
    private const int GameObjectType = 1;
    private const int MeshRendererType = 2;
    private const int MeshFilterType = 3;

    private static Writer Floats(Writer writer, params float[] values)
    {
        foreach (float value in values) writer.U32(BitConverter.SingleToUInt32Bits(value));
        return writer;
    }

    private static byte[] Transform(long gameObject, long father, float[] position, params long[] children)
    {
        var writer = Floats(new Writer().I32(0).I64(gameObject), 0, 0, 0, 1);
        Floats(writer, position);
        Floats(writer, 1, 1, 1);
        writer.I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    private static byte[] GameObject(string name, params long[] components)
    {
        var writer = new Writer().I32(components.Length);
        foreach (long component in components) writer.I32(0).I64(component);
        return writer.I32(0).Prefixed(name).ToArray();
    }

    private static byte[] MeshFilter(long gameObject, long mesh) => new Writer().I32(0).I64(gameObject).I32(0).I64(mesh).ToArray();

    private static AssetRow Row(SerializedFile file, long pathId) => new("test.assets", file, file.ObjectsByPathId[pathId], "GameObject", "");

    private static readonly AssetCatalog EmptyCatalog = new([], [], new Dictionary<string, StreamSource>(), []);

    private static SerializedFile Scene() => SerializedFile.Open(BuildSerialized(17,
        [(4, false), (1, false), (23, false), (33, false)],
        [
            (10, GameObjectType, GameObject("Root", 1)),
            (11, GameObjectType, GameObject("Arm", 2)),
            (12, GameObjectType, GameObject("Leg", 3, 30, 40)),
            (1, TransformType, Transform(10, 0, [1, 2, 3], 2, 3)),
            (2, TransformType, Transform(11, 1, [0, 5, 0])),
            (3, TransformType, Transform(12, 1, [0, 0, -4])),
            (30, MeshRendererType, RendererReaderTests.MeshRendererPayload(12, 20)),
            (40, MeshFilterType, MeshFilter(12, 99)),
        ])).Value!;

    [Fact]
    public void BuildsTheHierarchyInChildOrderWithUnityTransforms()
    {
        var file = Scene();

        var result = GltfTreeBuilder.Build(EmptyCatalog, Row(file, 10));

        Assert.True(result.IsOk, result.Error);
        var scene = result.Value!.Scene;
        Assert.Equal(new[] { 0 }, scene.Roots);
        Assert.Equal(new[] { "Root", "Arm", "Leg" }, scene.Nodes.Select(node => node.Name));
        Assert.Equal(new[] { 1, 2 }, scene.Nodes[0].Children);
        Assert.Equal(new System.Numerics.Vector3(1, 2, 3), scene.Nodes[0].Translation);
        Assert.Equal(new System.Numerics.Vector3(0, 5, 0), scene.Nodes[1].Translation);
        Assert.Equal(new System.Numerics.Vector3(1, 1, 1), scene.Nodes[1].Scale);
    }

    [Fact]
    public void RendererWhoseMeshIsMissingExportsAnEmptyNode()
    {
        var file = Scene();

        var result = GltfTreeBuilder.Build(EmptyCatalog, Row(file, 10));

        Assert.True(result.IsOk, result.Error);
        Assert.Null(result.Value!.Scene.Nodes[2].Mesh);
        Assert.Empty(result.Value.Scene.Meshes);
        Assert.Equal(0, result.Value.SkippedMeshes);
    }

    [Fact]
    public void RefusesAnObjectThatIsNotAGameObject()
    {
        var file = Scene();

        var result = GltfTreeBuilder.Build(EmptyCatalog, new AssetRow("test.assets", file, file.ObjectsByPathId[1], "Transform", ""));

        Assert.Equal("object is not a GameObject", result.Error);
    }
}
