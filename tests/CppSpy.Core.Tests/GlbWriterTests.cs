using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class GlbWriterTests
{
    private static readonly byte[] PngStub = [1, 2, 3, 4];

    [Fact]
    public void WritesGlbHeaderAndJsonAndBinChunks()
    {
        var glb = GlbWriter.Write(TriangleScene()).Value!;

        Assert.Equal("glTF", Encoding.ASCII.GetString(glb, 0, 4));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(4)));
        Assert.Equal((uint)glb.Length, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(8)));
        Assert.Equal("JSON", Encoding.ASCII.GetString(glb, 16, 4));
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        Assert.Equal(0, jsonLength % 4);
        int binHeader = 20 + jsonLength;
        Assert.Equal("BIN\0", Encoding.ASCII.GetString(glb, binHeader + 4, 4));
        Assert.Equal(glb.Length, binHeader + 8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binHeader)));
    }

    [Fact]
    public void ConvertsNodeTransformsFromLeftToRightHanded()
    {
        var (json, _) = Parse(GlbWriter.Write(TriangleScene()).Value!);

        var root = json.RootElement.GetProperty("nodes")[0];
        AssertVector(root.GetProperty("translation"), -3, 4, 5);
        AssertVector(root.GetProperty("rotation"), 0.5, -0.5, -0.5, 0.5);
        AssertVector(root.GetProperty("scale"), 1, 2, 3);
        Assert.Equal(1, root.GetProperty("children")[0].GetInt32());
        Assert.Equal(0, json.RootElement.GetProperty("scenes")[0].GetProperty("nodes")[0].GetInt32());
    }

    [Fact]
    public void MirrorsPositionsAndNormalsAndFlipsWinding()
    {
        var (json, bin) = Parse(GlbWriter.Write(TriangleScene()).Value!);
        var attributes = json.RootElement.GetProperty("meshes")[0].GetProperty("primitives")[0].GetProperty("attributes");
        var positions = json.RootElement.GetProperty("accessors")[attributes.GetProperty("POSITION").GetInt32()];

        Assert.Equal(3, positions.GetProperty("count").GetInt32());
        Assert.Equal("VEC3", positions.GetProperty("type").GetString());
        AssertVector(positions.GetProperty("min"), -2, 0, 0);
        AssertVector(positions.GetProperty("max"), -1, 1, 0);
        var values = ReadFloats(json, bin, attributes.GetProperty("POSITION").GetInt32(), 9);
        Assert.Equal(new float[] { -1, 0, 0, -2, 0, 0, -1, 1, 0 }, values);
        var normals = ReadFloats(json, bin, attributes.GetProperty("NORMAL").GetInt32(), 9);
        Assert.Equal(new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 }, normals);
    }

    [Fact]
    public void FlipsUvVAndSwapsSecondAndThirdIndex()
    {
        var (json, bin) = Parse(GlbWriter.Write(TriangleScene()).Value!);
        var primitive = json.RootElement.GetProperty("meshes")[0].GetProperty("primitives")[0];

        var uvs = ReadFloats(json, bin, primitive.GetProperty("attributes").GetProperty("TEXCOORD_0").GetInt32(), 6);
        Assert.Equal(new float[] { 0, 1, 1, 1, 0, 0 }, uvs);
        var indices = ReadUShorts(json, bin, primitive.GetProperty("indices").GetInt32(), 3);
        Assert.Equal(new ushort[] { 0, 2, 1 }, indices);
        Assert.Equal(0, primitive.GetProperty("material").GetInt32());
    }

    [Fact]
    public void EmbedsTheImageAndLinksMaterialTexture()
    {
        var (json, bin) = Parse(GlbWriter.Write(TriangleScene()).Value!);

        var image = json.RootElement.GetProperty("images")[0];
        Assert.Equal("image/png", image.GetProperty("mimeType").GetString());
        var view = json.RootElement.GetProperty("bufferViews")[image.GetProperty("bufferView").GetInt32()];
        int offset = view.GetProperty("byteOffset").GetInt32();
        Assert.Equal(PngStub, bin.AsSpan(offset, view.GetProperty("byteLength").GetInt32()).ToArray());
        var material = json.RootElement.GetProperty("materials")[0].GetProperty("pbrMetallicRoughness");
        AssertVector(material.GetProperty("baseColorFactor"), 1, 0.5, 0.25, 1);
        Assert.Equal(0, material.GetProperty("baseColorTexture").GetProperty("index").GetInt32());
        Assert.Equal(0, json.RootElement.GetProperty("textures")[0].GetProperty("source").GetInt32());
    }

    [Fact]
    public void UsesUnsignedIntIndicesWhenAnIndexDoesNotFitInShort()
    {
        var positions = new float[70001 * 3];
        var scene = new GltfScene(
            [new GltfScene.Node("big", Vector3.Zero, Quaternion.Identity, Vector3.One, 0, [])],
            [0],
            [new GltfScene.Mesh("big", [new GltfScene.Primitive(positions, null, null, [0, 1, 70000], null)])],
            [],
            []);

        var (json, _) = Parse(GlbWriter.Write(scene).Value!);

        var accessor = json.RootElement.GetProperty("accessors")[json.RootElement.GetProperty("meshes")[0].GetProperty("primitives")[0].GetProperty("indices").GetInt32()];
        Assert.Equal(5125, accessor.GetProperty("componentType").GetInt32());
        Assert.Equal(3, accessor.GetProperty("count").GetInt32());
    }

    [Fact]
    public void RefusesIndexOutOfRangeOfTheVertices()
    {
        var scene = TriangleScene() with
        {
            Meshes = [new GltfScene.Mesh("tri", [new GltfScene.Primitive([0, 0, 0, 1, 0, 0, 0, 1, 0], null, null, [0, 1, 3], null)])],
        };

        var result = GlbWriter.Write(scene);

        Assert.False(result.IsOk);
        Assert.Equal("mesh tri: index is out of range of the vertices", result.Error);
    }

    [Fact]
    public void RefusesIndexCountThatIsNotATriangleList()
    {
        var scene = TriangleScene() with
        {
            Meshes = [new GltfScene.Mesh("tri", [new GltfScene.Primitive([0, 0, 0, 1, 0, 0, 0, 1, 0], null, null, [0, 1], null)])],
        };

        Assert.Equal("mesh tri: index count is not a list of triangles", GlbWriter.Write(scene).Error);
    }

    [Fact]
    public void RefusesMaterialThatPointsToAMissingImage()
    {
        var scene = TriangleScene() with { Images = [] };

        Assert.Equal("material mat points to a missing image", GlbWriter.Write(scene).Error);
    }

    private static GltfScene TriangleScene()
    {
        var nodes = new[]
        {
            new GltfScene.Node("root", new Vector3(3, 4, 5), new Quaternion(0.5f, 0.5f, 0.5f, 0.5f), new Vector3(1, 2, 3), 0, [1]),
            new GltfScene.Node("child", Vector3.Zero, Quaternion.Identity, Vector3.One, null, []),
        };
        var primitive = new GltfScene.Primitive(
            [1, 0, 0, 2, 0, 0, 1, 1, 0],
            [0, 0, 1, 0, 0, 1, 0, 0, 1],
            [0, 0, 1, 0, 0, 1],
            [0, 1, 2],
            0);
        return new GltfScene(nodes, [0], [new GltfScene.Mesh("tri", [primitive])], [new GltfScene.Material("mat", new Vector4(1, 0.5f, 0.25f, 1), new GltfScene.TextureRef(0, Vector2.One, Vector2.Zero), 0, 1, Vector3.Zero, null, null, "OPAQUE", 0.5f, false)], [new GltfScene.Image("img", PngStub)]);
    }

    private static (JsonDocument Json, byte[] Bin) Parse(byte[] glb)
    {
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        var json = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        int binStart = 20 + jsonLength;
        int binLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binStart));
        return (json, glb.AsSpan(binStart + 8, binLength).ToArray());
    }

    private static float[] ReadFloats(JsonDocument json, byte[] bin, int accessor, int count)
    {
        var view = AccessorView(json, accessor);
        var result = new float[count];
        for (int i = 0; i < count; i++) result[i] = BitConverter.ToSingle(bin, view.Offset + i * 4);
        return result;
    }

    private static ushort[] ReadUShorts(JsonDocument json, byte[] bin, int accessor, int count)
    {
        var view = AccessorView(json, accessor);
        var result = new ushort[count];
        for (int i = 0; i < count; i++) result[i] = BitConverter.ToUInt16(bin, view.Offset + i * 2);
        return result;
    }

    private static (int Offset, int Length) AccessorView(JsonDocument json, int accessor)
    {
        var access = json.RootElement.GetProperty("accessors")[accessor];
        var view = json.RootElement.GetProperty("bufferViews")[access.GetProperty("bufferView").GetInt32()];
        return (view.GetProperty("byteOffset").GetInt32(), view.GetProperty("byteLength").GetInt32());
    }

    private static void AssertVector(JsonElement element, params double[] expected)
    {
        Assert.Equal(expected.Length, element.GetArrayLength());
        for (int i = 0; i < expected.Length; i++) Assert.Equal(expected[i], element[i].GetDouble(), 6);
    }
}
