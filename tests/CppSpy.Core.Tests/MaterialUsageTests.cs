using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class MaterialUsageTests
{
    private static byte[] Material(string name, int fileId, long texturePath) =>
        new Writer().Prefixed(name)
            .I32(0).I64(0)
            .Prefixed("")
            .I32(0)
            .Byte(0).Zeros(3)
            .I32(2000)
            .I32(0)
            .I32(0)
            .I32(1).Prefixed("_MainTex").I32(fileId).I64(texturePath).Zeros(16)
            .I32(0)
            .I32(0)
            .ToArray();

    private static AssetRow TextureRow(AssetCatalog catalog) =>
        catalog.Rows.Single(row => row.TypeName == "Texture2D");

    [Fact]
    public void FindsMaterialsThatPointAtTheTextureInTheSameFile()
    {
        var file = BuildSerialized(17, [(28, false), (21, false)],
            [(5, 0, new Writer().Prefixed("Albedo").Pad4().ToArray()), (6, 1, Material("Wall", 0, 5)), (7, 1, Material("Floor", 0, 99))]);
        var catalog = AssetCatalog.Load([("level0", file)]);

        var found = MaterialUsage.Find(catalog, TextureRow(catalog));

        Assert.Equal(["Wall"], found.Select(row => row.Name));
    }

    [Fact]
    public void IgnoresAPointerToTheSamePathIdInAnotherFile()
    {
        var file = BuildSerialized(17, [(28, false), (21, false)],
            [(5, 0, new Writer().Prefixed("Albedo").Pad4().ToArray()), (6, 1, Material("Wall", 1, 5))],
            "archive:/other.assets");
        var catalog = AssetCatalog.Load([("level0", file)]);

        Assert.Empty(MaterialUsage.Find(catalog, TextureRow(catalog)));
    }

    [Fact]
    public void ReturnsNothingWhenNoMaterialUsesTheTexture()
    {
        var file = BuildSerialized(17, [(28, false), (21, false)],
            [(5, 0, new Writer().Prefixed("Albedo").Pad4().ToArray()), (7, 1, Material("Floor", 0, 99))]);
        var catalog = AssetCatalog.Load([("level0", file)]);

        Assert.Empty(MaterialUsage.Find(catalog, TextureRow(catalog)));
    }
}
