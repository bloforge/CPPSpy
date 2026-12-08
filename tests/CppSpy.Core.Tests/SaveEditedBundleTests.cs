using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class SaveEditedBundleTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-bundle-save-" + Guid.NewGuid().ToString("N"));

    public SaveEditedBundleTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void SaveBundleWritesTheEditedObjectIntoANewBundle()
    {
        byte[] serialized = BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);
        byte[] input = BundleLayoutTests.Write(UnityBundle.Open(BundleLayoutTests.SimpleBundle()).Value!, new Dictionary<int, byte[]> { [0] = serialized });
        var catalog = AssetCatalog.Load([("game.unity3d", input)]);
        var row = catalog.Rows.Single();
        var session = new AssetEditSession();
        session.Stage(row, AssetEditSession.EncodeText(row, Bytes("hello world")).Value!);

        var changed = session.ChangedBundles(catalog.Bundles);
        string output = Path.Combine(_folder, "game.edited.unity3d");
        var saved = session.SaveBundle(catalog.Bundles, "game.unity3d", output);

        Assert.Equal(new[] { "game.unity3d" }, changed);
        Assert.True(saved.IsOk, saved.Error);
        var reopened = UnityBundle.Open(File.ReadAllBytes(output)).Value!;
        var file = SerializedFile.Open(reopened.Read(0).Value!).Value!;
        Assert.Equal(Bytes("hello world"), file.TextAssetBytes(file.Objects[0]).Value);
    }

    [Fact]
    public void SaveBundleRefusesABundleWithoutEdits()
    {
        byte[] input = BundleLayoutTests.SimpleBundle();
        var catalog = AssetCatalog.Load([("game.unity3d", input)]);
        var session = new AssetEditSession();

        var saved = session.SaveBundle(catalog.Bundles, "game.unity3d", Path.Combine(_folder, "x.unity3d"));

        Assert.False(saved.IsOk);
        Assert.False(File.Exists(Path.Combine(_folder, "x.unity3d")));
    }
}
