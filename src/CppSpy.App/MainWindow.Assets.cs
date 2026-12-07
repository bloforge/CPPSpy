using System.IO;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private sealed record LoadedAssets(Workspace Workspace, AssetCatalog Catalog, string Title, IReadOnlySet<string> Paths);

    private LoadedAssets? _loadedAssets;

    private async Task BrowseUnityAssetsAsync()
    {
        if (await LoadAssetsAsync() is not { } loaded) return;
        OpenAssetBrowser(loaded, null);
    }

    private async Task<LoadedAssets?> LoadAssetsAsync()
    {
        if (_ws is null) return null;
        var workspace = _ws;
        if (_loadedAssets is { } cached && cached.Workspace == workspace) return cached;
        List<(string Name, byte[] Bytes)> files;
        string title;
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (workspace.ArchivePath is { } archivePath)
        {
            title = Path.GetFileName(archivePath);
            loadedPaths.Add(Path.GetFullPath(archivePath));
            SetBusy(true, "reading unity assets...");
            var loaded = await Task.Run(() => ReadArchiveAssets(archivePath));
            if (workspace != _ws) return null;
            if (!loaded.IsOk)
            {
                SetBusy(false, loaded.Error!);
                return null;
            }
            files = loaded.Value!;
            if (files.Count == 0)
            {
                SetBusy(false, $"no unity asset files in {PathDisplay.Mask(archivePath)}");
                return null;
            }
        }
        else
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a Unity asset file",
                Filter = "Unity asset files|*.assets;*.sharedAssets*;*.unity3d;*.bundle;*.split0;globalgamemanagers*;level*|All files (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true) return null;
            title = Path.GetFileName(dialog.FileName);
            var loaded = await Task.Run(() => ReadFileAssets(dialog.FileName));
            if (!loaded.IsOk)
            {
                StatusState.Text = loaded.Error!;
                return null;
            }
            files = loaded.Value!;
            string folder = Path.GetDirectoryName(dialog.FileName) ?? "";
            foreach (var file in files) loadedPaths.Add(Path.GetFullPath(Path.Combine(folder, file.Name)));
        }

        SetBusy(true, "reading unity assets...");
        var catalog = await Task.Run(() => AssetCatalog.Load(files));
        if (workspace != _ws) return null;
        SetBusy(false, $"read {catalog.Rows.Count:N0} object(s) from {title}");
        if (catalog.Rows.Count == 0)
        {
            StatusState.Text = catalog.Skipped.Count > 0 ? catalog.Skipped[0] : $"no objects in {title}";
            return null;
        }
        var result = new LoadedAssets(workspace, catalog, title, loadedPaths);
        if (workspace.ArchivePath is not null) _loadedAssets = result;
        return result;
    }

    private void OpenAssetBrowser(LoadedAssets loaded, MonoScriptInfo? script)
    {
        var (workspace, catalog, title, _) = loaded;
        string key = script is null ? $"assets:{title}" : $"assets:{title}:{script.Namespace}.{script.ClassName}";
        OpenDoc(key, () =>
        {
            var doc = new AssetBrowserDocument(title, catalog, () => workspace.Il2Cpp, OpenHierarchy, loaded.Paths, script);
            doc.OpenClassRequested += OpenClassOfScript;
            return (doc, doc.Title);
        }, preview: false);
    }

    private void OpenHierarchy(AssetRow row)
    {
        OpenDoc($"hierarchy:{row.File}", () =>
        {
            var doc = new SceneHierarchyDocument(row.File, row.Serialized);
            return (doc, doc.Title);
        }, preview: false);
    }

    private static Result<List<(string Name, byte[] Bytes)>> ReadArchiveAssets(string archivePath)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<List<(string Name, byte[] Bytes)>>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var files = new List<(string, byte[])>();
        foreach (var name in archive.AllFileNames().Where(name => AssetCatalog.IsAssetName(name) || AssetCatalog.IsStreamName(name)))
        {
            var read = archive.Read(name);
            if (read.IsOk) files.Add((name, read.Value!));
        }
        return Result<List<(string Name, byte[] Bytes)>>.Ok(files);
    }

    private static Result<List<(string Name, byte[] Bytes)>> ReadFileAssets(string path)
    {
        string? stem = path.EndsWith(".split0", StringComparison.OrdinalIgnoreCase) ? path[..^".split0".Length] : null;
        var paths = new List<string> { path };
        if (stem is not null)
            for (int index = 1; File.Exists($"{stem}.split{index}"); index++) paths.Add($"{stem}.split{index}");
        string scripts = Path.Combine(Path.GetDirectoryName(path) ?? "", "globalgamemanagers.assets");
        if (File.Exists(scripts) && !paths.Contains(scripts, StringComparer.OrdinalIgnoreCase)) paths.Add(scripts);
        paths.AddRange(Directory.EnumerateFiles(Path.GetDirectoryName(path) ?? "", "*.resS"));
        try
        {
            return Result<List<(string Name, byte[] Bytes)>>.Ok(paths.Select(file => (Path.GetFileName(file), File.ReadAllBytes(file))).ToList());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<List<(string Name, byte[] Bytes)>>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }
}
