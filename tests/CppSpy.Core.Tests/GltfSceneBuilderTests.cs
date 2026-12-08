using System.Buffers.Binary;
using System.Text.Json;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class GltfSceneBuilderTests
{
    private static readonly float[] Positions = [2, 0, 0, 3, 0, 0, 2, 1, 0];

    [Fact]
    public void MeshBecomesOneNodeWithOnePrimitiveInTheSameOrder()
    {
        var mesh = new MeshReader.MeshData("Tri", 3, Positions, null, null, [0u, 1, 2], 0);

        var scene = GltfSceneBuilder.ForMesh(mesh);

        Assert.Single(scene.Nodes);
        Assert.Equal(0, scene.Nodes[0].Mesh);
        Assert.Equal("Tri", scene.Meshes[0].Name);
        Assert.Equal(Positions, scene.Meshes[0].Primitives[0].Positions);
        Assert.Equal(new uint[] { 0, 1, 2 }, scene.Meshes[0].Primitives[0].Indices);
        Assert.Null(scene.Meshes[0].Primitives[0].Normals);
    }

    [Fact]
    public void UnnamedMeshIsNamedMesh()
    {
        var mesh = new MeshReader.MeshData("", 3, Positions, null, null, [0u, 1, 2], 0);

        Assert.Equal("mesh", GltfSceneBuilder.ForMesh(mesh).Meshes[0].Name);
    }

    [Fact]
    public void WrittenGlbKeepsTheMeshNameAndTheMirroredFirstVertex()
    {
        var mesh = new MeshReader.MeshData("Tri", 3, Positions, null, null, [0u, 1, 2], 0);

        var glb = GlbWriter.Write(GltfSceneBuilder.ForMesh(mesh));

        Assert.True(glb.IsOk, glb.Error);
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.Value.AsSpan(12));
        using var json = JsonDocument.Parse(glb.Value.AsMemory(20, jsonLength));
        Assert.Equal("Tri", json.RootElement.GetProperty("meshes")[0].GetProperty("name").GetString());
        AssertMirroredBounds(json);
    }

    private static void AssertMirroredBounds(JsonDocument json)
    {
        var positions = json.RootElement.GetProperty("accessors")[0];
        Assert.Equal(-3, positions.GetProperty("min")[0].GetDouble(), 6);
        Assert.Equal(-2, positions.GetProperty("max")[0].GetDouble(), 6);
    }
}
