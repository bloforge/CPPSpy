using System.Numerics;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class SceneInspectorTests
{
    private static byte[] GameObject(string name, int layer, ushort tag, bool active, params long[] components)
    {
        var writer = new Writer().I32(components.Length);
        foreach (long component in components) writer.I32(0).I64(component);
        return writer.I32(layer).Prefixed(name).U16(tag).Byte(active ? (byte)1 : (byte)0).ToArray();
    }

    private static byte[] Transform(long gameObject, Vector3 position, long father, params long[] children)
    {
        var writer = new Writer().I32(0).I64(gameObject);
        writer.U32(BitConverter.SingleToUInt32Bits(0)).U32(BitConverter.SingleToUInt32Bits(0)).U32(BitConverter.SingleToUInt32Bits(0)).U32(BitConverter.SingleToUInt32Bits(1));
        writer.U32(BitConverter.SingleToUInt32Bits(position.X)).U32(BitConverter.SingleToUInt32Bits(position.Y)).U32(BitConverter.SingleToUInt32Bits(position.Z));
        writer.U32(BitConverter.SingleToUInt32Bits(1)).U32(BitConverter.SingleToUInt32Bits(1)).U32(BitConverter.SingleToUInt32Bits(1));
        writer.I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    private static Func<ObjectPointer, AssetRow?> Resolve(SerializedFile file) => pointer => PointerTargets.Find(null, file, "test", pointer);

    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(4, false), (1, false), (33, false)], objects)).Value!;

    [Fact]
    public void ReadsGameObjectFields()
    {
        var info = GameObjectInfo.Read(GameObject("Crate", 5, 2, true, 1, 99), true).Value!;

        Assert.Equal("Crate", info.Name);
        Assert.Equal(5, info.Layer);
        Assert.Equal(2, info.Tag);
        Assert.True(info.IsActive);
        Assert.Equal([1L, 99L], info.Components.Select(pointer => pointer.PathId));
    }

    [Fact]
    public void ComponentCountBeyondTheObjectFails()
    {
        var data = new Writer().I32(1000).ToArray();

        Assert.False(GameObjectInfo.Read(data, true).IsOk);
    }

    [Fact]
    public void DescribesComponentsAndLocalTransform()
    {
        var file = Open(
            (10, 1, GameObject("Crate", 0, 0, false, 1, 99)),
            (1, 0, Transform(10, new Vector3(1, 2, 3), 0)));

        var inspected = SceneInspector.Describe(file, "test", 10, null, Resolve(file)).Value!;

        Assert.Equal("Crate", inspected.Info.Name);
        Assert.False(inspected.Info.IsActive);
        Assert.Equal(["Transform", "missing component"], inspected.Components.Select(component => component.Label));
        Assert.Equal(new Vector3(1, 2, 3), inspected.Transform!.Position);
        Assert.Equal(new Vector3(1, 1, 1), inspected.Transform.Scale);
        Assert.Equal(0, inspected.Transform.ChildCount);
    }

    [Fact]
    public void ListsObjectsThatPointAtTheGameObject()
    {
        var file = Open(
            (10, 1, GameObject("Crate", 0, 0, true, 1)),
            (1, 0, Transform(10, new Vector3(0, 0, 0), 0)));

        var inspected = SceneInspector.Describe(file, "test", 10, null, Resolve(file)).Value!;

        Assert.Equal([1L], inspected.ReferencedBy.Select(reference => reference.PathId));
    }

    [Fact]
    public void TransformOpensItsGameObject()
    {
        var file = Open((10, 1, GameObject("Crate", 0, 0, true, 1)), (1, 0, Transform(10, new Vector3(0, 0, 0), 0)));

        var inspected = SceneInspector.Describe(file, "test", 1, null, Resolve(file)).Value!;

        Assert.Equal(10, inspected.PathId);
        Assert.Equal("Crate", inspected.Info.Name);
    }

    [Fact]
    public void MissingObjectFails()
    {
        var file = Open((10, 1, GameObject("Crate", 0, 0, true)));

        Assert.False(SceneInspector.Describe(file, "test", 42, null, Resolve(file)).IsOk);
    }

    [Fact]
    public void MeshFilterNamesItsMeshWhenTheFileHasIt()
    {
        var file = Open(
            (10, 1, GameObject("Crate", 0, 0, true, 2)),
            (2, 2, new Writer().I32(0).I64(10).I32(0).I64(7).ToArray()),
            (7, 0, Transform(10, new Vector3(0, 0, 0), 0)));

        var section = SceneInspector.Describe(file, "test", 10, null, Resolve(file)).Value!.Sections[0];

        Assert.Equal("MeshFilter", section.Title);
        Assert.Equal(["mesh: Transform Crate in test [7]"], section.Lines);
        Assert.Equal([7L], section.References.Select(reference => reference.Object.PathId));
    }

    [Fact]
    public void MeshFilterWithMissingMeshSaysSo()
    {
        var file = Open(
            (10, 1, GameObject("Crate", 0, 0, true, 2)),
            (2, 2, new Writer().I32(0).I64(10).I32(0).I64(7).ToArray()));

        var section = SceneInspector.Describe(file, "test", 10, null, Resolve(file)).Value!.Sections[0];

        Assert.Equal(["mesh: path id 7 not in this file"], section.Lines);
        Assert.Empty(section.References);
    }
}
