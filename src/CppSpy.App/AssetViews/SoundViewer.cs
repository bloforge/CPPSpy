using System.IO;
using System.Threading;
using System.Windows;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SoundViewer : IAssetViewer
{
    private const int WaveformBuckets = 640;
    private static int _cleaned;

    public bool CanShow(AssetRow row) => row.TypeName == "AudioClip";

    public Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        string name = string.IsNullOrWhiteSpace(context.Row.Name) ? "sound" : context.Row.Name;
        var panel = new SoundPlayerPanel($"loading {name}...", token => Prepare(context, token), AppSettings.Shared,
            direction => Step(context, direction));
        return Task.FromResult(Result<FrameworkElement>.Ok(panel));
    }

    private static Result<SoundPlayerPanel.SoundLoad> Prepare(AssetViewContext context, CancellationToken token)
    {
        if (Interlocked.Exchange(ref _cleaned, 1) == 0) DeleteOldPreviews();
        var info = AudioClipReader.Read(context.Row.Serialized, context.Row.Object);
        if (!info.IsOk) return Result<SoundPlayerPanel.SoundLoad>.Fail(info.Error!);
        var wave = AudioClipReader.ToWave(info.Value!, context.Catalog.Streams);
        if (!wave.IsOk) return Result<SoundPlayerPanel.SoundLoad>.Fail(wave.Error!);
        if (token.IsCancellationRequested) return Result<SoundPlayerPanel.SoundLoad>.Fail("preview cancelled");
        var peaks = AudioWaveform.FromWave(wave.Value!, WaveformBuckets);
        if (!peaks.IsOk) return Result<SoundPlayerPanel.SoundLoad>.Fail(peaks.Error!);
        var written = WritePreview(wave.Value!);
        if (!written.IsOk) return Result<SoundPlayerPanel.SoundLoad>.Fail(written.Error!);
        var clip = info.Value!;
        string summary = $"{clip.Name}   {clip.Channels} ch   {clip.Frequency} hz   {clip.BitsPerSample} bit";
        return Result<SoundPlayerPanel.SoundLoad>.Ok(new SoundPlayerPanel.SoundLoad(written.Value!, peaks.Value!, clip.Length, summary));
    }

    private static void Step(AssetViewContext context, int direction)
    {
        var rows = context.Shown?.Invoke() ?? context.Catalog.Rows;
        int index = -1;
        for (int i = 0; i < rows.Count && index < 0; i++)
            if (ReferenceEquals(rows[i], context.Row)) index = i;
        if (index < 0) return;
        for (int i = index + direction; i >= 0 && i < rows.Count; i += direction)
        {
            if (rows[i].TypeName != "AudioClip") continue;
            context.Select(rows[i]);
            return;
        }
    }

    private static string PreviewFolder() => Path.Combine(Path.GetTempPath(), "CPPSpy", "sound");

    private static void DeleteOldPreviews()
    {
        try
        {
            string folder = PreviewFolder();
            if (!Directory.Exists(folder)) return;
            var cutoff = DateTime.UtcNow.AddDays(-1);
            foreach (string file in Directory.EnumerateFiles(folder, "*.wav"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static Result<string> WritePreview(byte[] wav)
    {
        string folder = PreviewFolder();
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, wav);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail("cannot write the preview file");
        }
    }
}
