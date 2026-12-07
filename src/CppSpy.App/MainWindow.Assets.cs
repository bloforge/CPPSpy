using System.IO;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task BrowseUnityAssetsAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        List<(string Name, byte[] Bytes)> files;
        string title;
        if (workspace.ArchivePath is { } archivePath)
        {
            title = Path.GetFileName(archivePath);
            var loaded = await Task.Run(() => ReadArchiveAssets(archivePath));
            if (!loaded.IsOk)
            {
                StatusState.Text = loaded.Error!;
                return;
            }
            files = loaded.Value!;
            if (files.Count == 0)
            {
                StatusState.Text = $"no unity asset files in {PathDisplay.Mask(archivePath)}";
                return;
            }
        }
        else
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a Unity asset file",
                Filter = "Unity asset files|*.assets;*.sharedAssets*;*.unity3d;*.bundle;*.split0;globalgamemanagers*;level*|All files (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true) return;
            title = Path.GetFileName(dialog.FileName);
            var loaded = await Task.Run(() => ReadFileAssets(dialog.FileName));
            if (!loaded.IsOk)
            {
                StatusState.Text = loaded.Error!;
                return;
            }
            files = loaded.Value!;
        }

        SetBusy(true, "reading unity assets...");
        var catalog = await Task.Run(() => AssetCatalog.Load(files));
        SetBusy(false, $"read {catalog.Rows.Count:N0} object(s) from {title}");
        if (catalog.Rows.Count == 0)
        {
            StatusState.Text = catalog.Skipped.Count > 0 ? catalog.Skipped[0] : $"no objects in {title}";
            return;
        }
        OpenDoc($"assets:{title}", () =>
        {
            var doc = new AssetBrowserDocument(title, catalog);
            return (doc, doc.Title);
        }, preview: false);
    }

    private static Result<List<(string Name, byte[] Bytes)>> ReadArchiveAssets(string archivePath)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<List<(string Name, byte[] Bytes)>>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var files = new List<(string, byte[])>();
        foreach (var name in archive.FileNames().Where(AssetCatalog.IsAssetName))
        {
            var read = archive.Read(name);
            if (read.IsOk) files.Add((name, read.Value!));
        }
        return Result<List<(string Name, byte[] Bytes)>>.Ok(files);
    }

    private static Result<List<(string Name, byte[] Bytes)>> ReadFileAssets(string path)
    {
        string? stem = path.EndsWith(".split0", StringComparison.OrdinalIgnoreCase) ? path[..^".split0".Length] : null;
        var parts = new List<string>();
        if (stem is null) parts.Add(path);
        else
            for (int index = 0; File.Exists($"{stem}.split{index}"); index++) parts.Add($"{stem}.split{index}");

        long total = parts.Sum(p => new FileInfo(p).Length);
        if (total > Array.MaxLength) return Result<List<(string Name, byte[] Bytes)>>.Fail($"{Path.GetFileName(path)} is too large to open");
        var contents = parts.Select(File.ReadAllBytes).ToList();
        byte[] bytes = contents.Count == 1 ? contents[0] : SerializedFile.JoinSplitParts(contents);
        return Result<List<(string Name, byte[] Bytes)>>.Ok([(Path.GetFileName(path), bytes)]);
    }
}
