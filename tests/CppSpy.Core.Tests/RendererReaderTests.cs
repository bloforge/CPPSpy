using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class RendererReaderTests
{
    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(23, false), (137, false)], objects)).Value!;

    internal static Writer RendererBase(long gameObject, params long[] materials)
    {
        var writer = new Writer().I32(0).I64(gameObject)
            .Byte(1).Byte(1).Byte(0).Byte(0).Byte(0).Byte(0).Byte(0).Byte(0).Byte(0).Zeros(3)
            .U32(1).I32(0)
            .U16(0).U16(0).Zeros(32)
            .I32(materials.Length);
        foreach (long material in materials) writer.I32(0).I64(material);
        writer.U16(0).U16(0);
        for (int i = 0; i < 3; i++) writer.I32(0).I64(0);
        return writer.U32(0).U16(0xFFFF).Zeros(2);
    }

    internal static byte[] MeshRendererPayload(long gameObject, params long[] materials)
    {
        var writer = RendererBase(gameObject, materials);
        writer.I32(0).I64(0).I32(0).I64(0);
        return writer.ToArray();
    }

    [Fact]
    public void ReadsMeshRendererMaterialsAndEndsExactlyAtTheLayout()
    {
        var file = Open((5, 0, MeshRendererPayload(10, 20, 21)));

        var renderer = RendererReader.Read(file, file.ObjectsByPathId[5]);

        Assert.True(renderer.IsOk, renderer.Error);
        Assert.Equal(new[] { 20L, 21L }, renderer.Value!.Materials.Select(pointer => pointer.PathId));
        Assert.Null(renderer.Value.Mesh);
    }

    [Fact]
    public void ReadsSkinnedMeshPointerAfterTheBase()
    {
        var payload = RendererBase(10, 20)
            .I32(0).Byte(0).Byte(0).Zeros(2)
            .I32(0).I64(77)
            .I32(0)
            .ToArray();
        var file = Open((6, 1, payload));

        var renderer = RendererReader.Read(file, file.ObjectsByPathId[6]);

        Assert.True(renderer.IsOk, renderer.Error);
        Assert.Equal(77L, renderer.Value!.Mesh!.PathId);
        Assert.Equal(20L, renderer.Value.Materials[0].PathId);
    }

    [Fact]
    public void RefusesARendererWithBytesLeftOver()
    {
        var file = Open((5, 0, MeshRendererPayload(10, 20).Append((byte)0).ToArray()));

        var renderer = RendererReader.Read(file, file.ObjectsByPathId[5]);

        Assert.False(renderer.IsOk);
        Assert.Contains("does not end where its layout says", renderer.Error);
    }

    [Fact]
    public void RefusesAnObjectThatIsNotARenderer()
    {
        var file = Open((5, 0, new byte[24]));
        var transform = new SerializedObject(5, 4, 0, 24);

        var renderer = RendererReader.Read(file, transform);

        Assert.Equal("object is not a renderer", renderer.Error);
    }
}
