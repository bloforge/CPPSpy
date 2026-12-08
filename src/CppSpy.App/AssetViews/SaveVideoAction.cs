using System.IO;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SaveVideoAction : IAssetAction
{
    private sealed record Saved(byte[] Data, string Extension, string Name);

    public string Header => "Save video...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "VideoClip";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var loaded = await Task.Run(() => Load(context, row));
        if (!loaded.IsOk)
        {
            context.Status($"failed to export {row.Name}");
            MessageBox.Show(context.Owner, loaded.Error!, "Cannot export video", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var saved = loaded.Value!;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save video clip",
            Filter = $"video (*{saved.Extension})|*{saved.Extension}|All files (*.*)|*.*",
            FileName = SafeName(saved.Name) + saved.Extension,
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string path = dialog.FileName;
        try
        {
            await Task.Run(() => File.WriteAllBytes(path, saved.Data));
            context.Status($"exported {Path.GetFileName(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            context.Status($"failed to export {Path.GetFileName(path)}");
            MessageBox.Show(context.Owner, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static Result<Saved> Load(AssetActionContext context, AssetRow row)
    {
        var info = VideoClipReader.Read(row.Serialized, row.Object);
        if (!info.IsOk) return Result<Saved>.Fail(info.Error!);
        var payload = VideoClipReader.Payload(info.Value!, context.Catalog.Streams);
        if (!payload.IsOk) return Result<Saved>.Fail(payload.Error!);
        byte[] data = payload.Value!;
        if (data.Length == 0) return Result<Saved>.Fail("video clip has no data");
        string name = string.IsNullOrWhiteSpace(info.Value!.Name) ? row.Name : info.Value.Name;
        return Result<Saved>.Ok(new Saved(data, VideoClipReader.ContainerExtension(data), name));
    }

    private static string SafeName(string name)
    {
        string text = string.IsNullOrWhiteSpace(name) ? "video" : name;
        foreach (char character in Path.GetInvalidFileNameChars()) text = text.Replace(character, '_');
        return text;
    }
}
