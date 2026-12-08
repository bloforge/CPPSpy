using System.Buffers.Binary;
using System.Collections.Generic;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class RendererInfoReaderTests
{
    [Fact]
    public void ReadsTheMaterialsOfAMeshRendererAndEndsAtTheObjectSize()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Pointer(0, 28));
        bytes.AddRange(new byte[56]);
        bytes.AddRange(I32(1));
        bytes.AddRange(Pointer(3, 6));
        bytes.AddRange(new byte[72]);

        var result = RendererInfoReader.ParseFields(bytes.ToArray(), false, 2022, false);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new ObjectPointer(0, 28), result.Value!.GameObject);
        Assert.Equal(new[] { new ObjectPointer(3, 6) }, result.Value.Materials);
        Assert.Null(result.Value.Mesh);
    }

    [Fact]
    public void Unity6MeshRendererHasOneMoreHeadInt()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Pointer(0, 9));
        bytes.AddRange(new byte[60]);
        bytes.AddRange(I32(0));
        bytes.AddRange(new byte[72]);

        var result = RendererInfoReader.ParseFields(bytes.ToArray(), false, 6000, false);

        Assert.True(result.IsOk, result.Error);
        Assert.Empty(result.Value!.Materials);
    }

    [Fact]
    public void ReadsTheMeshBonesAndRootOfASkinnedMeshRenderer()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Pointer(0, 5));
        bytes.AddRange(new byte[56]);
        bytes.AddRange(I32(1));
        bytes.AddRange(Pointer(0, 125));
        bytes.AddRange(new byte[48]);
        bytes.AddRange(I32(0));
        bytes.AddRange([0, 1, 0, 0]);
        bytes.AddRange(Pointer(0, 403));
        bytes.AddRange(I32(2));
        bytes.AddRange(Pointer(0, 10));
        bytes.AddRange(Pointer(0, 11));
        bytes.AddRange(I32(1));
        bytes.AddRange(I32(0));
        bytes.AddRange(Pointer(0, 10));
        bytes.AddRange(new byte[24]);
        bytes.AddRange([1, 0, 0, 0]);

        var result = RendererInfoReader.ParseFields(bytes.ToArray(), true, 2022, false);

        Assert.True(result.IsOk, result.Error);
        var info = result.Value!;
        Assert.True(info.Skinned);
        Assert.Equal(new ObjectPointer(0, 403), info.Mesh);
        Assert.Equal(new[] { new ObjectPointer(0, 10), new ObjectPointer(0, 11) }, info.Bones);
        Assert.Equal(new ObjectPointer(0, 10), info.RootBone);
        Assert.Equal(new[] { new ObjectPointer(0, 125) }, info.Materials);
    }

    [Fact]
    public void RefusesAMaterialCountThatIsLargerThanTheObject()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Pointer(0, 1));
        bytes.AddRange(new byte[56]);
        bytes.AddRange(I32(1000));

        var result = RendererInfoReader.ParseFields(bytes.ToArray(), false, 2022, false);

        Assert.False(result.IsOk);
    }

    [Fact]
    public void PrefersMainTextureThenBaseMap()
    {
        var slots = new List<MaterialReader.TexEnv>
        {
            new("_BumpMap", new ObjectPointer(0, 4), System.Numerics.Vector2.One, System.Numerics.Vector2.Zero),
            new("_BaseMap", new ObjectPointer(0, 5), System.Numerics.Vector2.One, System.Numerics.Vector2.Zero),
            new("_MainTex", new ObjectPointer(0, 6), System.Numerics.Vector2.One, System.Numerics.Vector2.Zero),
        };

        Assert.Equal("_MainTex", MaterialTexture.Choose(slots)!.Name);
        Assert.Equal("_BaseMap", MaterialTexture.Choose(slots.Where(slot => slot.Name != "_MainTex").ToList())!.Name);
        Assert.Equal("_BumpMap", MaterialTexture.Choose(slots.Where(slot => slot.Name is "_BumpMap").ToList())!.Name);
        Assert.Null(MaterialTexture.Choose([new("_MainTex", new ObjectPointer(0, 0), System.Numerics.Vector2.One, System.Numerics.Vector2.Zero)]));
    }

    private static byte[] Pointer(int fileId, long pathId) => [.. I32(fileId), .. I64(pathId)];

    private static byte[] I32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] I64(long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, value);
        return bytes;
    }
}
