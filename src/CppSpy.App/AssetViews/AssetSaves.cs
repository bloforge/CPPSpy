using System.IO;
using System.Threading;
using Microsoft.Win32;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class AssetSaves
{
    private const long ApkOverheadBytes = 16L << 20;

    public static async Task SaveFilesAsync(AssetActionContext context)
    {
        if (context.Edits.Count == 0)
        {
            context.Status("no changes to save");
            return;
        }
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the edited file" };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string folder = dialog.FolderName;
        context.Status("saving edited file...");
        var saved = await Task.Run(() => context.Edits.Save(context.Catalog.Bundles, folder, context.LoadedPaths));
        context.Status(saved.IsOk
            ? $"saved {string.Join(", ", saved.Value!.Select(path => Path.GetFileName(path)))} as new file(s); the input is unchanged. A package must be re-signed, so put the file into it yourself"
            : saved.Error!);
    }

    public static async Task SaveBundlesAsync(AssetActionContext context)
    {
        if (context.Edits.Count == 0)
        {
            context.Status("no changes to save");
            return;
        }
        var names = context.Edits.ChangedBundles(context.Catalog.Bundles);
        if (names.Count == 0)
        {
            context.Status("the edited objects are not inside a bundle; use Save Edited File");
            return;
        }
        foreach (string name in names)
        {
            var bundle = context.Catalog.Bundles.First(item => item.Name == name).Bundle;
            long needed = bundle.Entries.Sum(entry => entry.Size) + (1L << 20);
            var dialog = new SaveFileDialog
            {
                Title = $"Save the edited bundle {Path.GetFileName(name)}",
                Filter = "Unity bundles (*.unity3d;*.bundle)|*.unity3d;*.bundle|All files (*.*)|*.*",
                FileName = Suggest(name, ".edited"),
                InitialDirectory = FolderOf(context.ArchivePath),
                OverwritePrompt = false,
            };
            if (dialog.ShowDialog(context.Owner) != true) return;
            string output = dialog.FileName;
            if (Problem(context, output, needed) is { } problem)
            {
                context.Status(problem);
                return;
            }
            var cancel = Begin(context, $"saving {Path.GetFileName(output)}...");
            var progress = new Progress<long>(done => context.Status($"saving {Path.GetFileName(output)}... {Percent(done, needed)}%"));
            var saved = await Task.Run(() => context.Edits.SaveBundle(context.Catalog.Bundles, name, output, cancel.Token, progress));
            End(context, cancel, saved, $"saved {Path.GetFileName(output)}; the input is unchanged. The bundle is not in a signed package, so check it in the game");
        }
    }

    public static async Task SaveApkAsync(AssetActionContext context)
    {
        if (context.Edits.Count == 0)
        {
            context.Status("no changes to save");
            return;
        }
        if (context.ArchivePath is not { } source)
        {
            context.Status("this file was not opened from a package; use Save Edited Bundle");
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "Save the edited package as a new file",
            Filter = "Android packages (*.apk)|*.apk|All files (*.*)|*.*",
            FileName = Suggest(source, "-edited"),
            InitialDirectory = FolderOf(source),
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string output = dialog.FileName;
        long needed = new FileInfo(source).Length + ApkOverheadBytes;
        if (Problem(context, output, needed) is { } problem)
        {
            context.Status(problem);
            return;
        }
        var cancel = Begin(context, $"saving {Path.GetFileName(output)}...");
        var saved = await Task.Run(() => context.Edits.SaveAsArchive(context.Catalog.Bundles, context.Catalog.Streams, source, output, cancel.Token));
        End(context, cancel, saved, $"saved {Path.GetFileName(output)}; the package is not signed. Sign it before you install it, the input is unchanged");
    }

    private static CancellationTokenSource Begin(AssetActionContext context, string state) =>
        context.Owner is MainWindow window ? window.BeginCancellable(state) : new CancellationTokenSource();

    private static void End<T>(AssetActionContext context, CancellationTokenSource cancel, Result<T> result, string success)
    {
        string state = cancel.IsCancellationRequested ? "save cancelled" : result.IsOk ? success : result.Error!;
        if (context.Owner is MainWindow window) window.EndCancellable(cancel, state);
        context.Status(state);
        cancel.Dispose();
    }

    private static string? Problem(AssetActionContext context, string output, long needed)
    {
        string full = Path.GetFullPath(output);
        if (context.ArchivePath is not null && full == Path.GetFullPath(context.ArchivePath)) return "refusing to write over the input package";
        if (context.LoadedPaths.Contains(full)) return "refusing to write over a loaded file";
        if (File.Exists(full)) return $"{Path.GetFileName(full)} already exists; choose another name";
        string? root = Path.GetPathRoot(full);
        if (root is not null && new DriveInfo(root).AvailableFreeSpace < needed)
            return $"not enough free space on {root}: about {(needed >> 20):N0} MB needed";
        return null;
    }

    private static string Suggest(string path, string suffix)
    {
        string file = Path.GetFileName(path);
        return $"{Path.GetFileNameWithoutExtension(file)}{suffix}{Path.GetExtension(file)}";
    }

    private static string? FolderOf(string? path) => string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path);

    private static int Percent(long done, long total) => total <= 0 ? 0 : (int)Math.Min(100, done * 100 / total);
}
