using System.IO;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SaveSoundsAction : IAssetAction
{
    private readonly string _extension;

    public SaveSoundsAction(string extension)
    {
        _extension = extension;
    }

    public string Header => $"Save sounds as {_extension.TrimStart('.').ToUpperInvariant()}...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count > 0 && rows.All(row => row.TypeName == "AudioClip");

    public async Task RunAsync(AssetActionContext context)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for the sounds" };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string folder = dialog.FolderName;
        var rows = context.Rows.ToList();
        var progress = new Progress<string>(context.Status);
        var failures = await Task.Run(() => SaveAll(context, rows, folder, progress));
        string message = $"saved {rows.Count - failures.Count} of {rows.Count} sounds to {PathDisplay.Mask(folder)}";
        context.Status(message);
        if (failures.Count == 0) return;
        string detail = string.Join(Environment.NewLine, failures.Take(20));
        if (failures.Count > 20) detail += $"{Environment.NewLine}and {failures.Count - 20} more";
        MessageBox.Show(context.Owner, $"{message}{Environment.NewLine}{Environment.NewLine}{detail}", "Some sounds were not saved",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private List<string> SaveAll(AssetActionContext context, IReadOnlyList<AssetRow> rows, string folder, IProgress<string> progress)
    {
        var failures = new List<string>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string label = string.IsNullOrWhiteSpace(row.Name) ? row.Object.PathId.ToString() : row.Name;
            progress.Report($"saving sound {i + 1} of {rows.Count}: {label}");
            var bytes = Encode(row, context);
            if (!bytes.IsOk)
            {
                failures.Add($"{label}: {bytes.Error}");
                continue;
            }
            string name = AssetExporter.FileNameFor(row, used, _extension);
            used.Add(name);
            try
            {
                File.WriteAllBytes(Path.Combine(folder, name), bytes.Value!);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{label}: {exception.Message}");
            }
        }
        return failures;
    }

    private Result<byte[]> Encode(AssetRow row, AssetActionContext context)
    {
        var info = AudioClipReader.Read(row.Serialized, row.Object);
        if (!info.IsOk) return Result<byte[]>.Fail(info.Error!);
        if (_extension == ".wav") return AudioClipReader.ToWave(info.Value!, context.Catalog.Streams);
        var export = AudioClipReader.ToExport(info.Value!, context.Catalog.Streams);
        if (!export.IsOk) return Result<byte[]>.Fail(export.Error!);
        return export.Value!.Extension == ".ogg"
            ? Result<byte[]>.Ok(export.Value.Bytes)
            : Result<byte[]>.Fail(export.Value.Note ?? "this sound has no ogg form; save it as wav");
    }
}
