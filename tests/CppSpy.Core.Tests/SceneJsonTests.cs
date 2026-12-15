using System.Numerics;
using System.Text.Json;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class SceneJsonTests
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
        writer.U32(BitConverter.SingleToUInt32Bits(2)).U32(BitConverter.SingleToUInt32Bits(2)).U32(BitConverter.SingleToUInt32Bits(2));
        writer.I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }

    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(4, false), (1, false), (33, false)], objects)).Value!;

    private static SerializedFile Scene() => Open(
        (10, 1, GameObject("Root", 0, 0, true, 1)),
        (11, 1, GameObject("Crate", 8, 5, false, 2, 3)),
        (1, 0, Transform(10, new Vector3(0, 0, 0), 0, 2)),
        (2, 0, Transform(11, new Vector3(1, 2, 3), 1)),
        (3, 2, new Writer().I32(0).I64(11).I32(0).I64(7).ToArray()));

    private static JsonDocument Export(SerializedFile file, out int count)
    {
        using var stream = new MemoryStream();
        var result = SceneJson.Write(file, "level0", null, stream);
        Assert.True(result.IsOk, result.Error);
        count = result.Value;
        return JsonDocument.Parse(stream.ToArray());
    }

    [Fact]
    public void WritesChildObjectWithTransformAndFlags()
    {
        using var document = Export(Scene(), out int count);

        Assert.Equal(2, count);
        var root = document.RootElement.GetProperty("roots")[0];
        Assert.Equal("Root", root.GetProperty("name").GetString());
        var child = root.GetProperty("children")[0];
        Assert.Equal("Crate", child.GetProperty("name").GetString());
        Assert.False(child.GetProperty("active").GetBoolean());
        Assert.Equal(8, child.GetProperty("layer").GetInt32());
        Assert.Equal(5, child.GetProperty("tag").GetInt32());
        Assert.Equal(11, child.GetProperty("gameObject").GetProperty("pathId").GetInt64());
        var transform = child.GetProperty("transform");
        Assert.Equal(2, transform.GetProperty("pathId").GetInt64());
        Assert.Equal(3, transform.GetProperty("position").GetProperty("z").GetSingle());
        Assert.Equal(1, transform.GetProperty("rotation").GetProperty("w").GetSingle());
        Assert.Equal(2, transform.GetProperty("scale").GetProperty("x").GetSingle());
    }

    [Fact]
    public void WritesComponentsWithTypeAndReference()
    {
        using var document = Export(Scene(), out _);

        var components = document.RootElement.GetProperty("roots")[0].GetProperty("children")[0].GetProperty("components");
        Assert.Equal(["Transform", "MeshFilter"], components.EnumerateArray().Select(component => component.GetProperty("type").GetString()));
        var meshFilter = components[1];
        Assert.Equal(0, meshFilter.GetProperty("fileId").GetInt32());
        Assert.Equal(3, meshFilter.GetProperty("pathId").GetInt64());
        Assert.True(meshFilter.TryGetProperty("values", out _) || meshFilter.TryGetProperty("error", out _));
    }

    [Fact]
    public void MissingComponentIsNamed()
    {
        var file = Open((10, 1, GameObject("Root", 0, 0, true, 1, 99)), (1, 0, Transform(10, new Vector3(0, 0, 0), 0)));

        using var document = Export(file, out _);

        var components = document.RootElement.GetProperty("roots")[0].GetProperty("components");
        Assert.Equal("missing component", components[1].GetProperty("type").GetString());
        Assert.Equal(99, components[1].GetProperty("pathId").GetInt64());
    }

    [Fact]
    public void FileWithoutTransformsFails()
    {
        var file = Open((10, 1, GameObject("Root", 0, 0, true)));

        Assert.False(SceneJson.Write(file, "level0", null, new MemoryStream()).IsOk);
    }
}
