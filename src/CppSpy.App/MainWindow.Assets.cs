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
        AssetInputs inputs;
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
            inputs = loaded.Value!;
            if (inputs.Files.Count == 0)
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
            inputs = loaded.Value!;
            string folder = Path.GetDirectoryName(dialog.FileName) ?? "";
            foreach (var file in inputs.Files) loadedPaths.Add(Path.GetFullPath(Path.Combine(folder, file.Name)));
        }

        SetBusy(true, "reading unity assets...");
        var catalog = await Task.Run(() => AssetCatalog.Load(inputs.Files, inputs.Streams));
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

    private sealed record AssetInputs(List<(string Name, byte[] Bytes)> Files, List<StreamSource> Streams);

    private static Result<AssetInputs> ReadArchiveAssets(string archivePath)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<AssetInputs>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var wanted = new List<string>();
        var streams = new List<StreamSource>();
        foreach (var name in archive.AllFileNames())
        {
            if (AssetCatalog.IsStreamName(name))
            {
                string entry = name;
                streams.Add(new StreamSource(Path.GetFileName(entry), archive.EntryLength(entry) ?? 0, (offset, count) => ReadArchiveRange(archivePath, entry, offset, count)));
            }
            else if (AssetCatalog.IsAssetName(name))
            {
                wanted.Add(name);
            }
        }
        var contents = new byte[]?[wanted.Count];
        int readers = wanted.Any(InsideContainer) ? 1 : Math.Min(4, Environment.ProcessorCount);
        Parallel.For(0, readers, new ParallelOptions { MaxDegreeOfParallelism = readers }, reader =>
        {
            var own = reader == 0 ? opened : ApkArchive.Open(archivePath);
            if (!own.IsOk) return;
            for (int i = reader; i < contents.Length; i += readers) contents[i] = own.Value!.Read(wanted[i]).Value;
            if (reader > 0) own.Value!.Dispose();
        });
        var files = wanted.Zip(contents).Where(file => file.Second is not null).Select(file => (file.First, file.Second!)).ToList();
        return Result<AssetInputs>.Ok(new AssetInputs(files, streams));
    }

    private static bool InsideContainer(string name) =>
        Path.GetDirectoryName(name) is { } folder && folder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => ApkArchive.IsArchivePath(part) || part.EndsWith(".obb", StringComparison.OrdinalIgnoreCase));

    private static Result<byte[]> ReadArchiveRange(string archivePath, string entry, long offset, int count)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<byte[]>.Fail(opened.Error!);
        using var archive = opened.Value!;
        return archive.ReadRange(entry, offset, count);
    }

    private static Result<AssetInputs> ReadFileAssets(string path)
    {
        string? stem = path.EndsWith(".split0", StringComparison.OrdinalIgnoreCase) ? path[..^".split0".Length] : null;
        var paths = new List<string> { path };
        if (stem is not null)
            for (int index = 1; File.Exists($"{stem}.split{index}"); index++) paths.Add($"{stem}.split{index}");
        string folder = Path.GetDirectoryName(path) ?? "";
        string scripts = Path.Combine(folder, "globalgamemanagers.assets");
        if (File.Exists(scripts) && !paths.Contains(scripts, StringComparer.OrdinalIgnoreCase)) paths.Add(scripts);
        var streams = Directory.EnumerateFiles(folder).Where(AssetCatalog.IsStreamName).Select(file => new StreamSource(Path.GetFileName(file), new FileInfo(file).Length, (offset, count) => ReadFileRange(file, offset, count))).ToList();
        try
        {
            var files = paths.Select(file => (Path.GetFileName(file), File.ReadAllBytes(file))).ToList();
            return Result<AssetInputs>.Ok(new AssetInputs(files, streams));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<AssetInputs>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    private static Result<byte[]> ReadFileRange(string file, long offset, int count)
    {
        try
        {
            using var stream = File.OpenRead(file);
            stream.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[count];
            stream.ReadExactly(buffer);
            return Result<byte[]>.Ok(buffer);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]>.Fail($"cannot read {Path.GetFileName(file)}: {exception.Message}");
        }
    }
}
