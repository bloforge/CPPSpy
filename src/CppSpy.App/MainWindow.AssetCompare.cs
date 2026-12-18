using System.IO;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task CompareUnityAssetsAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        if (await LoadAssetsAsync() is not { } left || workspace != _ws) return;
        var dialog = new OpenFileDialog
        {
            Title = "Choose the other build",
            Filter = "Unity asset files or APKs|*.apk;*.aab;*.assets;*.sharedAssets*;*.unity3d;*.bundle;*.split0;globalgamemanagers*;level*|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        string otherName = Path.GetFileName(dialog.FileName);
        SetBusy(true, "reading the other build...");
        var right = await Task.Run(() => LoadOtherBuild(dialog.FileName));
        if (workspace != _ws) return;
        if (!right.IsOk)
        {
            SetBusy(false, right.Error!);
            return;
        }
        SetBusy(true, "comparing unity assets...");
        var lines = await Task.Run(() => AssetComparison.Compare(left.Catalog.Rows, right.Value!.Rows, CancellationToken.None));
        if (workspace != _ws) return;
        SetBusy(false, $"compared {left.Title} with {otherName}");
        OpenDoc($"asset-compare:{left.Title}:{otherName}", () =>
        {
            var view = new AssetCompareView(lines, left.Title, otherName);
            return (view, $"Asset Changes ({left.Title} / {otherName})");
        }, preview: false);
    }

    private static Result<AssetCatalog> LoadOtherBuild(string path)
    {
        var inputs = Path.GetExtension(path).ToLowerInvariant() is ".apk" or ".aab"
            ? AssetFiles.FromArchive(path)
            : AssetFiles.FromFile(path);
        if (!inputs.IsOk) return Result<AssetCatalog>.Fail(inputs.Error!);
        var catalog = AssetCatalog.Load([], inputs.Value!);
        return catalog.Rows.Count > 0
            ? Result<AssetCatalog>.Ok(catalog)
            : Result<AssetCatalog>.Fail($"no objects in {Path.GetFileName(path)}");
    }
}
