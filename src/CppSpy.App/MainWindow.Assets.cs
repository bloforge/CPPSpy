using System.IO;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private sealed record LoadedAssets(Workspace Workspace, AssetCatalog Catalog, string Title, IReadOnlySet<string> Paths);

    private const int BuildSettingsClassId = 141;

    private LoadedAssets? _loadedAssets;

    private bool _assetsLoading;

    private async Task BrowseUnityAssetsAsync()
    {
        if (_assetsLoading) return;
        _assetsLoading = true;
        LoadedAssets? loaded;
        try
        {
            loaded = await LoadAssetsAsync();
        }
        finally
        {
            _assetsLoading = false;
        }
        if (loaded is null) return;
        OpenAssetBrowser(loaded, null);
    }

    private async Task<LoadedAssets?> LoadAssetsAsync()
    {
        if (_ws is null) return null;
        var workspace = _ws;
        if (_loadedAssets is { } cached && cached.Workspace == workspace) return cached;
        IReadOnlyList<StreamSource> inputs;
        string title;
        var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (workspace.ArchivePath is { } archivePath)
        {
            title = Path.GetFileName(archivePath);
            loadedPaths.Add(Path.GetFullPath(archivePath));
            SetBusy(true, "reading unity assets...");
            var loaded = await Task.Run(() => AssetFiles.FromArchive(archivePath));
            if (workspace != _ws) return null;
            if (!loaded.IsOk)
            {
                SetBusy(false, loaded.Error!);
                return null;
            }
            inputs = loaded.Value!;
            if (inputs.All(file => AssetCatalog.IsStreamName(file.Name)))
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
            var loaded = await Task.Run(() => AssetFiles.FromFile(dialog.FileName));
            if (!loaded.IsOk)
            {
                StatusState.Text = loaded.Error!;
                return null;
            }
            inputs = loaded.Value!;
            string folder = Path.GetDirectoryName(dialog.FileName) ?? "";
            foreach (var file in inputs) loadedPaths.Add(Path.GetFullPath(Path.Combine(folder, file.Name)));
        }

        SetBusy(true, "reading unity assets...");
        var catalog = await Task.Run(() => AssetCatalog.Load([], inputs));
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

    private void OpenAsset(LoadedAssets loaded, AssetRow row)
    {
        OpenAssetBrowser(loaded, null);
        if (CurrentTab()?.Content is AssetBrowserDocument browser) browser.SelectRow(row);
    }

    private void OpenAssetBrowser(LoadedAssets loaded, MonoScriptInfo? script)
    {
        var (workspace, catalog, title, _) = loaded;
        string key = script is null ? $"assets:{title}" : $"assets:{title}:{script.Namespace}.{script.ClassName}";
        OpenDoc(key, () =>
        {
            var doc = new AssetBrowserDocument(title, catalog, () => workspace.Il2Cpp, row => OpenHierarchy(row, catalog), loaded.Paths, script, workspace.ArchivePath);
            doc.OpenClassRequested += OpenClassOfScript;
            return (doc, doc.Title);
        }, preview: false);
    }

    private async Task BrowseScenesAsync()
    {
        if (await LoadAssetsAsync() is not { } loaded) return;
        if (loaded.Catalog.Rows.FirstOrDefault(row => row.Object.ClassId == BuildSettingsClassId) is not { } settings)
        {
            StatusState.Text = "no build settings in the loaded files";
            return;
        }
        var scenes = BuildScenes.Read(settings.Serialized);
        if (!scenes.IsOk)
        {
            StatusState.Text = scenes.Error!;
            return;
        }
        var catalog = loaded.Catalog;
        var levels = catalog.Rows.Select(row => row.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        OpenDoc($"scenes:{loaded.Title}", () =>
        {
            var doc = new SceneListDocument(loaded.Title, scenes.Value!, levels.Contains, scene => OpenSceneHierarchy(catalog, scene));
            return (doc, doc.Title);
        }, preview: false);
    }

    private void OpenSceneHierarchy(AssetCatalog catalog, BuildScene scene)
    {
        if (catalog.Rows.FirstOrDefault(row => string.Equals(row.File, scene.LevelFile, StringComparison.OrdinalIgnoreCase)) is { } level)
            OpenHierarchy(level, catalog);
    }

    private void OpenHierarchy(AssetRow row, AssetCatalog catalog)
    {
        OpenDoc($"hierarchy:{row.File}", () =>
        {
            var doc = new SceneHierarchyDocument(row.File, row.Serialized, () => _ws?.Il2Cpp, catalog, target => OpenHierarchy(target, catalog));
            return (doc, doc.Title);
        }, preview: false);
    }
}
