using System.Numerics;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class GltfMaterialsTests
{
    private static MaterialReader.Info Info(MaterialReader.TexEnv[] textures, (string, float)[] floats, (string, Vector4)[] colors) =>
        new("mat", new ObjectPointer(0, 1), [], 2000, textures, [], floats, colors);

    private static int? Image(ObjectPointer pointer) => pointer.PathId == 5 ? 7 : null;

    [Fact]
    public void MainTextureTilingIsWrittenForGltfWithVFlipped()
    {
        var info = Info([new MaterialReader.TexEnv("_MainTex", new ObjectPointer(0, 5), new Vector2(2, 3), new Vector2(0.25f, 0.5f))], [], []);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.NotNull(material.BaseColorTexture);
        Assert.Equal(7, material.BaseColorTexture!.Image);
        Assert.Equal(new Vector2(2, 3), material.BaseColorTexture.Scale);
        Assert.Equal(new Vector2(0.25f, -2.5f), material.BaseColorTexture.Offset);
    }

    [Fact]
    public void BaseMapWinsOverMainTexAndColourComesFromColorProperty()
    {
        var info = Info(
            [new MaterialReader.TexEnv("_MainTex", new ObjectPointer(0, 9), Vector2.One, Vector2.Zero),
             new MaterialReader.TexEnv("_BaseMap", new ObjectPointer(0, 5), Vector2.One, Vector2.Zero)],
            [],
            [("_Color", new Vector4(1, 0, 0, 0.5f))]);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.Equal(7, material.BaseColorTexture!.Image);
        Assert.Equal(new Vector4(1, 0, 0, 0.5f), material.BaseColor);
    }

    [Fact]
    public void SmoothnessBecomesRoughnessAndMetallicIsRead()
    {
        var info = Info([], [("_Glossiness", 0.75f), ("_Metallic", 0.25f)], []);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.Equal(0.25f, material.Roughness, 6);
        Assert.Equal(0.25f, material.Metallic, 6);
    }

    [Fact]
    public void CutoutModeUsesTheCutoffValue()
    {
        var info = Info([], [("_Mode", 1f), ("_Cutoff", 0.3f)], []);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.Equal("MASK", material.AlphaMode);
        Assert.Equal(0.3f, material.AlphaCutoff, 6);
    }

    [Fact]
    public void TransparentModeIsBlendAndCullOffIsDoubleSided()
    {
        var info = Info([], [("_Mode", 3f), ("_Cull", 0f)], []);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.Equal("BLEND", material.AlphaMode);
        Assert.True(material.DoubleSided);
    }

    [Fact]
    public void NormalMapAndEmissionAreRead()
    {
        var info = Info(
            [new MaterialReader.TexEnv("_BumpMap", new ObjectPointer(0, 5), Vector2.One, Vector2.Zero)],
            [],
            [("_EmissionColor", new Vector4(0.1f, 0.2f, 0.3f, 1))]);

        var material = GltfMaterials.Build("mat", info, Image);

        Assert.Equal(7, material.NormalTexture!.Image);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), material.Emissive);
        Assert.Null(material.EmissiveTexture);
        Assert.Equal("OPAQUE", material.AlphaMode);
        Assert.False(material.DoubleSided);
    }

    [Fact]
    public void TextureWithoutAnImageIsOmitted()
    {
        var info = Info([new MaterialReader.TexEnv("_MainTex", new ObjectPointer(0, 99), Vector2.One, Vector2.Zero)], [], []);

        Assert.Null(GltfMaterials.Build("mat", info, Image).BaseColorTexture);
    }
}
