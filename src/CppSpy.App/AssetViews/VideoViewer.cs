using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class VideoViewer : IAssetViewer
{
    private const long MaxPreviewBytes = 2L << 30;
    private const int ChunkBytes = 4 << 20;
    private const int SniffBytes = 16;
    private static int _cleaned;

    private sealed record Header(VideoClipReader.Info Clip, string Summary);

    public bool CanShow(AssetRow row) => row.TypeName == "VideoClip";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var header = await Task.Run(() => ReadHeader(context));
        if (!header.IsOk) return Result<FrameworkElement>.Fail(header.Error!);
        var clip = header.Value!.Clip;
        var streams = context.Catalog.Streams;
        var panel = new VideoPlayerPanel(header.Value.Summary, (progress, token) => CopyToPreview(clip, streams, progress, token));
        return Result<FrameworkElement>.Ok(panel);
    }

    private static Result<Header> ReadHeader(AssetViewContext context)
    {
        if (Interlocked.Exchange(ref _cleaned, 1) == 0) DeleteOldPreviews();
        var info = VideoClipReader.Read(context.Row.Serialized, context.Row.Object);
        if (!info.IsOk) return Result<Header>.Fail(info.Error!);
        var clip = info.Value!;
        string summary = $"{clip.Name}   {clip.Width}x{clip.Height}   {clip.FrameRate.ToString("F2", CultureInfo.InvariantCulture)} fps   {clip.FrameCount} frames";
        return Result<Header>.Ok(new Header(clip, summary));
    }

    private static Result<string> CopyToPreview(VideoClipReader.Info clip, IReadOnlyDictionary<string, StreamSource> streams,
        IProgress<double> progress, CancellationToken token)
    {
        if (clip.Inline is { } inline)
        {
            if (inline.Length == 0) return Result<string>.Fail("video clip has no data");
            return WriteAll(inline, VideoClipReader.ContainerExtension(inline), progress);
        }
        string name = Path.GetFileName(clip.Source);
        if (!streams.TryGetValue(name, out var stream)) return Result<string>.Fail($"stream {name} is not in the loaded files");
        if (clip.Offset < 0 || clip.Size <= 0 || clip.Offset > stream.Length - clip.Size)
            return Result<string>.Fail("video data is out of range of its stream");
        if (clip.Size > MaxPreviewBytes)
            return Result<string>.Fail($"video clip is {clip.Size / (1 << 20)} MB, over the {MaxPreviewBytes >> 20} MB preview limit. use save video... to write it out");
        var sniff = stream.ReadRange(clip.Offset, (int)Math.Min(SniffBytes, clip.Size));
        if (!sniff.IsOk) return Result<string>.Fail(sniff.Error!);
        string extension = VideoClipReader.ContainerExtension(sniff.Value!);
        string folder = PreviewFolder();
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        try
        {
            Directory.CreateDirectory(folder);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            for (long done = 0; done < clip.Size;)
            {
                if (token.IsCancellationRequested) return Discard(path, "preview cancelled");
                int count = (int)Math.Min(ChunkBytes, clip.Size - done);
                var chunk = stream.ReadRange(clip.Offset + done, count);
                if (!chunk.IsOk) return Discard(path, chunk.Error!);
                output.Write(chunk.Value!, 0, count);
                done += count;
                progress.Report(done * 100.0 / clip.Size);
            }
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Discard(path, $"cannot write the preview file: {exception.Message}");
        }
    }

    private static Result<string> WriteAll(byte[] data, string extension, IProgress<double> progress)
    {
        string folder = PreviewFolder();
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, data);
            progress.Report(100);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail("cannot write the preview file");
        }
    }

    private static Result<string> Discard(string path, string error)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        return Result<string>.Fail(error);
    }

    private static string PreviewFolder() => Path.Combine(Path.GetTempPath(), "CPPSpy", "video");

    private static void DeleteOldPreviews()
    {
        try
        {
            string folder = PreviewFolder();
            if (!Directory.Exists(folder)) return;
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
