using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetCatalogTests
{
    private static AssetRow Row(string name, string typeName, long pathId) =>
        new("file.assets", null!, new SerializedObject(pathId, 0, 0, 0), typeName, name);

    private static byte[] TextAssetFile() =>
        BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);

    private static byte[] BundleWith(string entryName, byte[] entry)
    {
        byte[] info = new Writer().Zeros(16).I32(1).U32((uint)entry.Length).U32((uint)entry.Length).U16(0).I32(1)
            .I64(0).I64(entry.Length).U32(4).Str(entryName).ToArray();
        return new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x40).Pad16().Raw(info).Raw(entry).ToArray();
    }

    [Theory]
    [InlineData("level0", true)]
    [InlineData("globalgamemanagers", true)]
    [InlineData("data.unity3d", true)]
    [InlineData("sharedassets0.assets", true)]
    [InlineData("game.split0", true)]
    [InlineData("readme.txt", false)]
    public void AssetNamesAreRecognised(string name, bool expected) =>
        Assert.Equal(expected, AssetCatalog.IsAssetName(name));

    [Fact]
    public void ExportNameCannotLeaveTheFolder()
    {
        string name = AssetExporter.FileNameFor(Row("../../evil", "TextAsset", 7), new HashSet<string>(), ".bytes");

        Assert.Equal(".._.._evil_7.bytes", name);
        Assert.Equal(name, Path.GetFileName(name));
    }

    [Fact]
    public void ExportNameFallsBackToTheTypeName() =>
        Assert.Equal("Mesh_9.bin", AssetExporter.FileNameFor(Row("", "Mesh", 9), new HashSet<string>()));

    [Fact]
    public void DuplicateExportNamesGetASuffix()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string first = AssetExporter.FileNameFor(Row("a", "Mesh", 1), used);
        string second = AssetExporter.FileNameFor(Row("a", "Mesh", 1), used);

        Assert.Equal("a_1.bin", first);
        Assert.Equal("a_1_2.bin", second);
    }

    [Fact]
    public void FilterMatchesNameAndType()
    {
        var rows = new List<AssetRow> { Row("Player", "GameObject", 1), Row("Idle", "AnimationClip", 2), Row("Player", "MonoBehaviour", 3) };

        Assert.Equal(2, AssetCatalog.Filter(rows, "player", null).Count);
        Assert.Equal(new long[] { 3 }, AssetCatalog.Filter(rows, "player", "MonoBehaviour").Select(r => r.Object.PathId));
        Assert.Equal(3, AssetCatalog.Filter(rows, "", null).Count);
    }

    [Fact]
    public void LoadReadsASerializedFileDirectly()
    {
        var catalog = AssetCatalog.Load([("level0", TextAssetFile())]);

        var row = Assert.Single(catalog.Rows);
        Assert.Equal("TextAsset", row.TypeName);
        Assert.Equal("hi", row.Name);
        Assert.Empty(catalog.Skipped);
    }

    [Fact]
    public void LoadReadsSerializedEntriesInsideABundle()
    {
        byte[] bundle = BundleWith("level0", TextAssetFile());

        var catalog = AssetCatalog.Load([("data.unity3d", bundle)]);

        var row = Assert.Single(catalog.Rows);
        Assert.Equal("data.unity3d/level0", row.File);
        Assert.Equal("hi", row.Name);
    }

    [Fact]
    public void FindsAScriptThatIsStoredInAnotherFile()
    {
        byte[] script = new Writer().Prefixed("Player").I32(0).Zeros(16).Prefixed("Player").Prefixed("Game").Prefixed("Assembly-CSharp.dll").ToArray();
        byte[] behaviour = new Writer().I32(0).I64(5).Byte(1).Pad4().I32(2).I64(7).Prefixed("").I32(3).ToArray();
        var catalog = AssetCatalog.Load(
        [
            ("assets/bin/Data/level0", BuildSerialized(17, [(114, true)], [(1, 0, behaviour)], "library/unity default resources", "globalgamemanagers.assets")),
            ("assets/bin/Data/globalgamemanagers.assets", BuildSerialized(17, [(115, false)], [(7, 0, script)])),
        ]);

        var row = catalog.Rows.Single(r => r.TypeName == "MonoBehaviour");
        Assert.Equal(new MonoScriptInfo("Player", "Game", "Assembly-CSharp.dll"), row.Script);
        Assert.Single(AssetCatalog.Filter(catalog.Rows, "player", "MonoBehaviour"));
        Assert.Equal("Player_1.bin", AssetExporter.FileNameFor(row, new HashSet<string>()));
    }

    [Fact]
    public void JoinsSplitFilesInNumberOrder()
    {
        byte[] file = TextAssetFile();
        var parts = Enumerable.Range(0, 11).Select(i => ($"level0.split{i}", i < 10 ? file[(i * 10)..(i * 10 + 10)] : file[100..])).Reverse();

        var row = Assert.Single(AssetCatalog.Load(parts).Rows);

        Assert.Equal("level0", row.File);
        Assert.Equal("hi", row.Name);
    }

    [Fact]
    public void BadFilesAreReportedAndSkipped()
    {
        var catalog = AssetCatalog.Load([("junk.assets", "not an asset"u8.ToArray()), ("level1", TextAssetFile())]);

        Assert.Single(catalog.Rows);
        var skipped = Assert.Single(catalog.Skipped);
        Assert.StartsWith("junk.assets:", skipped);
    }

    [Fact]
    public void HexDumpShowsOffsetsBytesAndText()
    {
        string dump = AssetPreview.HexDump("AB\0"u8, 4096);

        Assert.StartsWith("00000000  41 42 00 ", dump);
        Assert.Contains("AB.", dump);
    }

    [Fact]
    public void ExportWritesTextAssetBytesToTheFolder()
    {
        var catalog = AssetCatalog.Load([("level0", TextAssetFile())]);
        string folder = Directory.CreateTempSubdirectory("cppspy-assets").FullName;

        var result = AssetExporter.ExportAll(catalog.Rows, folder);

        Assert.True(result.IsOk);
        Assert.Equal(1, result.Value);
        Assert.Equal(Bytes("xyz"), File.ReadAllBytes(Path.Combine(folder, "hi_1.bytes")));
    }
}
