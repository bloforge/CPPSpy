using System.Globalization;
using System.IO;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class VideoViewer : IAssetViewer
{
    private sealed record Prepared(string Path, string Summary);

    public bool CanShow(AssetRow row) => row.TypeName == "VideoClip";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var prepared = await Task.Run(() => Prepare(context));
        return prepared.IsOk
            ? Result<FrameworkElement>.Ok(new VideoPlayerPanel(prepared.Value!.Path, prepared.Value.Summary))
            : Result<FrameworkElement>.Fail(prepared.Error!);
    }

    private static Result<Prepared> Prepare(AssetViewContext context)
    {
        var info = VideoClipReader.Read(context.Row.Serialized, context.Row.Object);
        if (!info.IsOk) return Result<Prepared>.Fail(info.Error!);
        var clip = info.Value!;
        var payload = VideoClipReader.Payload(clip, context.Catalog.Streams);
        if (!payload.IsOk) return Result<Prepared>.Fail(payload.Error!);
        byte[] data = payload.Value!;
        if (data.Length == 0) return Result<Prepared>.Fail("video clip has no data");
        string extension = VideoClipReader.ContainerExtension(data);
        var written = WritePreview(data, extension);
        if (!written.IsOk) return Result<Prepared>.Fail(written.Error!);
        string summary = $"{clip.Name}   {clip.Width}x{clip.Height}   {clip.FrameRate.ToString("F2", CultureInfo.InvariantCulture)} fps   {clip.FrameCount} frames   {extension.TrimStart('.')}";
        return Result<Prepared>.Ok(new Prepared(written.Value!, summary));
    }

    private static Result<string> WritePreview(byte[] data, string extension)
    {
        string folder = Path.Combine(Path.GetTempPath(), "CPPSpy", "video");
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, data);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail("cannot write the preview file");
        }
    }
}
