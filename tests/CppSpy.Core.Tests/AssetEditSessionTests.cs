using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetEditSessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-edit-" + Guid.NewGuid().ToString("N"));

    public AssetEditSessionTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static byte[] TextAssetFile() =>
        BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);

    private static AssetRow FirstRow(string file) => AssetCatalog.Load([(file, TextAssetFile())]).Rows.Single();

    [Fact]
    public void SaveWritesANewFileWithTheEditedText()
    {
        var row = FirstRow("level0");
        var session = new AssetEditSession();
        session.Stage(row, AssetEditSession.EncodeText(row, Bytes("hello world")).Value!);

        var saved = session.Save([], _folder, new HashSet<string>());

        Assert.True(saved.IsOk, saved.Error);
        string path = Path.Combine(_folder, "level0.edited");
        Assert.Equal([path], saved.Value!);
        var reopened = SerializedFile.Open(File.ReadAllBytes(path)).Value!;
        Assert.Equal("hi", reopened.ObjectName(reopened.Objects[0]));
        Assert.Equal(Bytes("hello world"), reopened.TextAssetBytes(reopened.Objects[0]).Value);
    }

    [Fact]
    public void SaveRefusesAPathOfALoadedFile()
    {
        var row = FirstRow("level0");
        var session = new AssetEditSession();
        session.Stage(row, Bytes("x"));
        string target = Path.GetFullPath(Path.Combine(_folder, "level0.edited"));

        var saved = session.Save([], _folder, new HashSet<string> { target });

        Assert.False(saved.IsOk);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void SaveNeverOverwritesAnExistingFile()
    {
        string existing = Path.Combine(_folder, "level0.edited");
        File.WriteAllBytes(existing, Bytes("keep"));
        var row = FirstRow("level0");
        var session = new AssetEditSession();
        session.Stage(row, Bytes("x"));

        var saved = session.Save([], _folder, new HashSet<string>());

        Assert.False(saved.IsOk);
        Assert.Equal(Bytes("keep"), File.ReadAllBytes(existing));
    }

    [Fact]
    public void UndoRemovesTheChangeAndSaveHasNothingToWrite()
    {
        var row = FirstRow("level0");
        var session = new AssetEditSession();
        session.Stage(row, Bytes("x"));

        Assert.True(session.IsChanged(row));
        Assert.True(session.Undo(row));
        Assert.False(session.IsChanged(row));
        Assert.False(session.Save([], _folder, new HashSet<string>()).IsOk);
    }

    [Fact]
    public void EncodeTextRefusesAnObjectThatIsNotATextAsset()
    {
        var row = FirstRow("level0") with { TypeName = "MonoBehaviour" };

        Assert.False(AssetEditSession.EncodeText(row, Bytes("x")).IsOk);
    }
}
